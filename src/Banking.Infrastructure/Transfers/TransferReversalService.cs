using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Domain.Exceptions;
using Banking.Infrastructure.Idempotency;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Transfers;

internal sealed class TransferReversalService(BankingDbContext db, TransferService transfers,
    OperationContext operation) : ITransferReversalService
{
    private const string OperationType = "TransferReversal";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TransferReversalResponse> ReverseAsync(ReverseTransferCommand command, CancellationToken ct)
    {
        if (command.RequesterRole != UserRoles.Admin)
            throw new ForbiddenException("Only administrators can reverse transfers.");
        if (command.TransferId == Guid.Empty || string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Length > 280
            || string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length > 256)
            throw new ArgumentException("Supply a transfer ID, reason (1–280 characters), and Idempotency-Key (1–256 characters).");

        var started = Stopwatch.GetTimestamp();
        using var activity = operation.StartOperationActivity("financial.transfer.reverse");
        try
        {
            var hash = RequestHasher.Hash(command);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await IdempotencyLocks.AcquireAsync(db, command.RequesterUserId, OperationType, command.IdempotencyKey, ct);
            var saved = await db.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(x =>
                x.UserId == command.RequesterUserId && x.OperationType == OperationType && x.IdempotencyKey == command.IdempotencyKey, ct);
            if (saved is not null)
            {
                if (saved.RequestHash != hash)
                {
                    OperationMetrics.RecordIdempotencyConflict(OperationType);
                    throw new IdempotencyConflictException("The same Idempotency-Key was already used with a different request payload.");
                }
                var replay = JsonSerializer.Deserialize<TransferReversalResponse>(saved.ResponsePayload, Json)!;
                OperationResponseMetadata.Restore(saved.ResponsePayload, operation, replay.Compensation.TransferId);
                await transaction.CommitAsync(ct);
                OperationMetrics.RecordIdempotencyReplay(OperationType);
                OperationMetrics.RecordFinancialOperation(OperationType, "replayed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return replay;
            }

            // Serialize all reversal attempts for this original, including different operators/keys.
            await IdempotencyLocks.AcquireAsync(db, Guid.Empty, OperationType, command.TransferId.ToString("N"), ct);
            var original = await db.TransfersReadModel.AsNoTracking().SingleOrDefaultAsync(x => x.Id == command.TransferId, ct)
                ?? throw new NotFoundException("Transfer was not found.");
            if (await db.TransferReversals.AnyAsync(x => x.OriginalTransferId == command.TransferId || x.CompensatingTransferId == command.TransferId, ct))
                throw new ConflictException("This transfer was already reversed or is itself a compensating transfer.");
            var journal = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(x =>
                x.OperationType == "Transfer" && x.OperationId == original.Id, ct)
                ?? throw new ConflictException("The original transfer has no operation-local journal; manual review is required.");
            if (original.Status != "Completed")
                throw new ConflictException("Only completed transfers can be reversed.");

            // Existing account locks, active-account checks and insufficient-funds rules still apply.
            var compensation = await transfers.PostAsync(new TransferMoneyCommand(original.DestinationAccountId,
                original.SourceAccountId, original.Amount, $"Reversal of {original.Id:D}: {command.Reason}",
                command.IdempotencyKey, command.RequesterUserId, command.RequesterRole), ct, authorizedReversal: true);
            var compensatingJournal = db.JournalEntries.Local.Single(x => x.OperationType == "Transfer" && x.OperationId == compensation.TransferId);
            var record = new TransferReversalRecord
            {
                OriginalTransferId = original.Id,
                CompensatingTransferId = compensation.TransferId,
                Reason = command.Reason,
                RequestedBy = command.RequesterUserId,
                CorrelationId = operation.CorrelationId,
                CreatedAt = compensation.OccurredOn
            };
            db.TransferReversals.Add(record);
            var response = new TransferReversalResponse(original.Id, compensation, journal.Id, compensatingJournal.Id,
                record.Reason, record.RequestedBy, record.CorrelationId, record.CreatedAt);
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                UserId = command.RequesterUserId,
                OperationType = OperationType,
                IdempotencyKey = command.IdempotencyKey,
                RequestHash = hash,
                ResponsePayload = OperationResponseMetadata.Serialize(response, operation).ToJsonString(Json),
                StatusCode = 201,
                CreatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            OperationMetrics.RecordFinancialOperation(OperationType, "completed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return response;
        }
        catch (Exception ex)
        {
            var outcome = ex is ConflictException or IdempotencyConflictException or ConcurrencyConflictException or DomainException ? "conflict" : "failed";
            OperationMetrics.RecordFinancialOperation(OperationType, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }

    public async Task<TransferReversalResponse> GetAsync(Guid originalTransferId, CancellationToken ct)
    {
        var record = await db.TransferReversals.AsNoTracking().SingleOrDefaultAsync(x => x.OriginalTransferId == originalTransferId, ct)
            ?? throw new NotFoundException("Transfer reversal was not found.");
        var compensation = await transfers.GetByIdAsync(new GetTransferByIdQuery(record.CompensatingTransferId, Guid.Empty, UserRoles.Admin), ct);
        var ids = new[] { originalTransferId, record.CompensatingTransferId };
        var journals = await db.JournalEntries.AsNoTracking().Where(x => x.OperationType == "Transfer" && ids.Contains(x.OperationId)).ToListAsync(ct);
        return new TransferReversalResponse(originalTransferId, compensation, journals.Single(x => x.OperationId == originalTransferId).Id,
            journals.Single(x => x.OperationId == record.CompensatingTransferId).Id, record.Reason, record.RequestedBy, record.CorrelationId, record.CreatedAt);
    }
}
