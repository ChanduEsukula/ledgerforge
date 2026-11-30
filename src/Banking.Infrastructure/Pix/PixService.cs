using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Messaging;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Application.Pix;
using Banking.Application.Transfers;
using Banking.Domain.Exceptions;
using Banking.Domain.Time;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Idempotency;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Transfers;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Pix;

internal sealed class PixService(
    BankingDbContext dbContext,
    TransferService transferService,
    IOutboxWriter outboxWriter,
    OperationContext operationContext) : IPixService
{
    private const string OperationType = "PixPayment";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> SupportedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Email",
        "FakeCpf",
        "Phone",
        "Random"
    };

    public async Task<PixKeyResponse> CreateKeyAsync(
        CreatePixKeyCommand command,
        CancellationToken cancellationToken = default)
    {
        EnsureSupportedType(command.Type);

        var account = await dbContext.AccountsReadModel
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == command.AccountId, cancellationToken)
            ?? throw new NotFoundException("Account was not found.");

        EnsureCanCreateKey(account, command.RequesterUserId, command.RequesterRole);

        var normalizedKey = NormalizeKey(command.Key);
        var keyAlreadyExists = await dbContext.PixKeys
            .AnyAsync(candidate => candidate.NormalizedKey == normalizedKey, cancellationToken);

        if (keyAlreadyExists)
        {
            throw new ConflictException("PIX key is already registered.");
        }

        var pixKey = new PixKeyRecord
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            OwnerUserId = account.OwnerUserId,
            Type = NormalizeType(command.Type),
            Key = command.Key.Trim(),
            NormalizedKey = normalizedKey,
            CreatedAt = UtcTimestamp.Now()
        };

        dbContext.PixKeys.Add(pixKey);
        await dbContext.SaveChangesAsync(cancellationToken);

        return ToResponse(pixKey);
    }

    public async Task<IReadOnlyCollection<PixKeyResponse>> GetKeysAsync(
        GetPixKeysQuery query,
        CancellationToken cancellationToken = default)
    {
        var keys = query.RequesterRole == UserRoles.Admin
            ? await dbContext.PixKeys.AsNoTracking().OrderBy(key => key.CreatedAt).ToListAsync(cancellationToken)
            : await dbContext.PixKeys
                .AsNoTracking()
                .Where(key => key.OwnerUserId == query.RequesterUserId)
                .OrderBy(key => key.CreatedAt)
                .ToListAsync(cancellationToken);

        return keys.Select(ToResponse).ToArray();
    }

    public async Task<PixPaymentResponse> PayAsync(
        PayPixCommand command,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = operationContext.StartOperationActivity("financial.pix");
        try
        {
            if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length > 256)
            {
                throw new ArgumentException("Idempotency-Key header must contain between 1 and 256 characters.", nameof(command.IdempotencyKey));
            }

            var destinationKey = NormalizeKey(command.DestinationKey);
            var requestHash = RequestHasher.Hash(new
            {
                command.SourceAccountId,
                DestinationKey = destinationKey,
                Amount = command.Amount.ToString("G29", CultureInfo.InvariantCulture),
                Description = command.Description ?? string.Empty
            });

            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await IdempotencyLocks.AcquireAsync(
                dbContext, command.RequesterUserId, OperationType, command.IdempotencyKey, cancellationToken);
            var existingRecord = await dbContext.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(record =>
                record.UserId == command.RequesterUserId && record.OperationType == OperationType
                && record.IdempotencyKey == command.IdempotencyKey, cancellationToken);
            if (existingRecord is not null)
            {
                if (existingRecord.RequestHash != requestHash)
                {
                    OperationMetrics.RecordIdempotencyConflict(OperationType);
                    throw new IdempotencyConflictException("The same Idempotency-Key was already used with a different request payload.");
                }

                var replay = JsonSerializer.Deserialize<PixPaymentResponse>(existingRecord.ResponsePayload, JsonOptions)
                    ?? throw new InvalidOperationException("Stored PIX response could not be deserialized.");
                OperationResponseMetadata.Restore(existingRecord.ResponsePayload, operationContext, replay.TransferId);
                await transaction.CommitAsync(cancellationToken);
                OperationMetrics.RecordIdempotencyReplay(OperationType);
                OperationMetrics.RecordFinancialOperation(OperationType, "replayed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return replay;
            }

            // Old PIX operations stored only a Transfer response. Never silently debit again on upgrade.
            var legacyRecord = await dbContext.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(record =>
                record.UserId == command.RequesterUserId && record.OperationType == "Transfer"
                && record.IdempotencyKey == $"pix:{command.IdempotencyKey}", cancellationToken);
            if (legacyRecord is not null)
            {
                using var payload = JsonDocument.Parse(legacyRecord.ResponsePayload);
                if (!payload.RootElement.TryGetProperty("operationOrigin", out var origin)
                    || origin.GetString() != "DirectTransfer")
                {
                    OperationMetrics.RecordIdempotencyConflict(OperationType);
                    throw new IdempotencyConflictException("This legacy PIX key has an ambiguous prior outcome and requires review; no new payment was posted.");
                }
            }

            var pixKey = await dbContext.PixKeys
                .AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.NormalizedKey == destinationKey, cancellationToken)
                ?? throw new NotFoundException("PIX key was not found.");

            var transfer = await transferService.PostAsync(
                new TransferMoneyCommand(
                    command.SourceAccountId,
                    pixKey.AccountId,
                    command.Amount,
                    command.Description,
                    command.IdempotencyKey,
                    command.RequesterUserId,
                    command.RequesterRole),
                cancellationToken);

            var response = new PixPaymentResponse(
                Guid.NewGuid(),
                transfer.TransferId,
                transfer.SourceAccountId,
                transfer.DestinationAccountId,
                pixKey.Key,
                transfer.Amount,
                transfer.Status,
                transfer.Description,
                transfer.OccurredOn);

            outboxWriter.Add(
                new PixPaymentCompletedIntegrationEvent(
                    response.PaymentId,
                    response.TransferId,
                    response.SourceAccountId,
                    response.DestinationAccountId,
                    response.DestinationKey,
                    response.Amount,
                    response.OccurredOn),
                operationContext.CorrelationId);

            dbContext.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                UserId = command.RequesterUserId,
                OperationType = OperationType,
                IdempotencyKey = command.IdempotencyKey,
                RequestHash = requestHash,
                ResponsePayload = OperationResponseMetadata.Serialize(response, operationContext).ToJsonString(JsonOptions),
                StatusCode = 201,
                CreatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            OperationMetrics.RecordFinancialOperation(OperationType, "completed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);

            return response;
        }
        catch (Exception ex)
        {
            var outcome = ex is IdempotencyConflictException or ConcurrencyConflictException or DomainException ? "conflict" : "failed";
            OperationMetrics.RecordFinancialOperation(OperationType, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
    }

    private static PixKeyResponse ToResponse(PixKeyRecord pixKey)
    {
        return new PixKeyResponse(
            pixKey.Id,
            pixKey.AccountId,
            pixKey.OwnerUserId,
            pixKey.Type,
            pixKey.Key,
            pixKey.CreatedAt);
    }

    private static void EnsureCanCreateKey(AccountReadModel account, Guid requesterUserId, string requesterRole)
    {
        if (requesterRole == UserRoles.Admin || account.OwnerUserId == requesterUserId)
        {
            return;
        }

        throw new ForbiddenException("Customers can create PIX keys only for their own accounts.");
    }

    private static void EnsureSupportedType(string type)
    {
        if (!SupportedTypes.Contains(type))
        {
            throw new ArgumentException("PIX key type must be Email, FakeCpf, Phone, or Random.", nameof(type));
        }
    }

    private static string NormalizeType(string type)
    {
        return SupportedTypes.Single(candidate => string.Equals(candidate, type, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("PIX key is required.", nameof(key));
        }

        return key.Trim().ToLowerInvariant();
    }
}
