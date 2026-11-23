using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Messaging;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Domain.Accounts;
using Banking.Domain.Exceptions;
using Banking.Domain.Time;
using Banking.Domain.ValueObjects;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Idempotency;
using Banking.Infrastructure.Ledger;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Statements;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Transfers;

internal sealed class TransferService(
    BankingDbContext dbContext,
    IEventStore eventStore,
    IOutboxWriter outboxWriter,
    LedgerPoster ledgerPoster,
    OperationContext operationContext) : ITransferService
{
    private const string AggregateType = "Account";
    private const string OperationType = "Transfer";
    private const string CompletedStatus = "Completed";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<TransferResponse> TransferAsync(
        TransferMoneyCommand command,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = operationContext.StartOperationActivity("financial.transfer");
        try
        {
            EnsureIdempotencyKey(command.IdempotencyKey);
            var requestHash = RequestHasher.Hash(command);

            // Begin the transaction before checking idempotency.
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

            // Serialize concurrent requests using the same idempotency key.
            await IdempotencyLocks.AcquireAsync(
                dbContext,
                command.RequesterUserId,
                OperationType,
                command.IdempotencyKey,
                cancellationToken);

            var existingRecord = await dbContext.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(record =>
                    record.UserId == command.RequesterUserId
                    && record.OperationType == OperationType
                    && record.IdempotencyKey == command.IdempotencyKey,
                    cancellationToken);

            if (existingRecord is not null)
            {
                if (existingRecord.RequestHash != requestHash)
                {
                    OperationMetrics.RecordIdempotencyConflict(OperationType);
                    throw new IdempotencyConflictException(
                        "The same Idempotency-Key was already used with a different request payload.");
                }

                var replay = JsonSerializer.Deserialize<TransferResponse>(
                    existingRecord.ResponsePayload,
                    JsonOptions)
                    ?? throw new InvalidOperationException(
                        "Stored idempotency response could not be deserialized.");

                OperationResponseMetadata.Restore(existingRecord.ResponsePayload, operationContext, replay.TransferId);
                await transaction.CommitAsync(cancellationToken);
                OperationMetrics.RecordIdempotencyReplay(OperationType);
                OperationMetrics.RecordFinancialOperation(OperationType, "replayed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return replay;
            }

            var response = await PostAsync(command, cancellationToken);

            dbContext.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                UserId = command.RequesterUserId,
                OperationType = OperationType,
                IdempotencyKey = command.IdempotencyKey,
                RequestHash = requestHash,
                ResponsePayload = SerializeDirectResponse(response),
                StatusCode = StatusCodes.Created,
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

    internal async Task<TransferResponse> PostAsync(
        TransferMoneyCommand command,
        CancellationToken cancellationToken,
        bool authorizedReversal = false)
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Transfer posting requires a caller-owned transaction.");
        }

        if (command.SourceAccountId == command.DestinationAccountId)
        {
            throw new SameAccountTransferException(
                "Source and destination accounts must be different.");
        }

        var locked = await AccountLocks.AcquireAsync(
            dbContext,
            [command.SourceAccountId, command.DestinationAccountId],
            cancellationToken);

        var sourceReadModel = locked[command.SourceAccountId];
        var destinationReadModel = locked[command.DestinationAccountId];

        if (!(authorizedReversal && command.RequesterRole == UserRoles.Admin))
        {
            EnsureCanTransfer(sourceReadModel, command.RequesterUserId, command.RequesterRole);
        }

        var sourceEvents = await eventStore.LoadAsync(
            new AccountId(command.SourceAccountId),
            cancellationToken);

        var destinationEvents = await eventStore.LoadAsync(
            new AccountId(command.DestinationAccountId),
            cancellationToken);

        var source = Account.Rehydrate(
            sourceEvents.Select(envelope => envelope.Event));

        var destination = Account.Rehydrate(
            destinationEvents.Select(envelope => envelope.Event));

        var sourceExpectedVersion = source.Version;
        var destinationExpectedVersion = destination.Version;
        var amount = Money.FromOperationAmount(command.Amount);

        using var activity = operationContext.StartActivity("financial.transfer.post");
        var operationId = Guid.NewGuid();
        operationContext.SetOperation(operationId);

        source.TransferTo(destination, amount, command.Description);

        await eventStore.AppendAsync(
            source.Id,
            AggregateType,
            sourceExpectedVersion,
            source.UncommittedEvents,
            CreateMetadata(command.RequesterUserId),
            cancellationToken);

        await eventStore.AppendAsync(
            destination.Id,
            AggregateType,
            destinationExpectedVersion,
            destination.UncommittedEvents,
            CreateMetadata(command.RequesterUserId),
            cancellationToken);

        UpdateAccountReadModel(sourceReadModel, source);
        UpdateAccountReadModel(destinationReadModel, destination);

        var response = new TransferResponse(
            operationId,
            source.Id.Value,
            destination.Id.Value,
            amount.Amount,
            CompletedStatus,
            command.Description ?? string.Empty,
            UtcTimestamp.Now());

        await ledgerPoster.StageTransferJournalAsync(
            response.TransferId,
            response.SourceAccountId,
            response.DestinationAccountId,
            response.Amount,
            response.OccurredOn,
            cancellationToken);

        outboxWriter.Add(
            new TransferCompletedIntegrationEvent(
                response.TransferId,
                response.SourceAccountId,
                response.DestinationAccountId,
                response.Amount,
                response.Description,
                response.OccurredOn),
            operationContext.CorrelationId);

        dbContext.StatementEntriesReadModel.AddRange(
            new StatementEntryReadModel
            {
                Id = Guid.NewGuid(),
                AccountId = source.Id.Value,
                OperationId = response.TransferId,
                OperationType = OperationType,
                Direction = "Debit",
                Amount = response.Amount,
                BalanceAfter = source.Balance.Amount,
                Description = response.Description,
                OccurredOn = response.OccurredOn
            },
            new StatementEntryReadModel
            {
                Id = Guid.NewGuid(),
                AccountId = destination.Id.Value,
                OperationId = response.TransferId,
                OperationType = OperationType,
                Direction = "Credit",
                Amount = response.Amount,
                BalanceAfter = destination.Balance.Amount,
                Description = response.Description,
                OccurredOn = response.OccurredOn
            });

        dbContext.TransfersReadModel.Add(new TransferReadModel
        {
            Id = response.TransferId,
            SourceAccountId = response.SourceAccountId,
            DestinationAccountId = response.DestinationAccountId,
            OwnerUserId = command.RequesterUserId,
            Amount = response.Amount,
            Status = response.Status,
            Description = response.Description,
            OccurredOn = response.OccurredOn
        });

        return response;
    }

    private string SerializeDirectResponse(TransferResponse response)
    {
        var payload = OperationResponseMetadata.Serialize(response, operationContext);

        // Distinguish direct transfers from ambiguous legacy PIX records.
        payload["operationOrigin"] = "DirectTransfer";

        return payload.ToJsonString(JsonOptions);
    }

    public async Task<TransferResponse> GetByIdAsync(
        GetTransferByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        var transfer = await dbContext.TransfersReadModel
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == query.TransferId,
                cancellationToken)
            ?? throw new NotFoundException("Transfer was not found.");

        if (query.RequesterRole != UserRoles.Admin
            && transfer.OwnerUserId != query.RequesterUserId)
        {
            throw new ForbiddenException(
                "Customers can access only their own transfers.");
        }

        return ToResponse(transfer);
    }

    private static void UpdateAccountReadModel(
        AccountReadModel readModel,
        Account account)
    {
        readModel.Status = account.Status.ToString();
        readModel.Balance = account.Balance.Amount;
        readModel.Version = account.Version;
        readModel.UpdatedAt = account.UpdatedAt;
    }

    private EventMetadata CreateMetadata(Guid requesterUserId)
    {
        return operationContext.CreateMetadata(requesterUserId);
    }

    private static void EnsureIdempotencyKey(string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)
            || idempotencyKey.Length > 256)
        {
            throw new ArgumentException(
                "Idempotency-Key header must contain between 1 and 256 characters.",
                nameof(idempotencyKey));
        }
    }

    private static void EnsureCanTransfer(
        AccountReadModel sourceAccount,
        Guid requesterUserId,
        string requesterRole)
    {
        if (requesterRole == UserRoles.Customer
            && sourceAccount.OwnerUserId == requesterUserId)
        {
            return;
        }

        throw new ForbiddenException(
            "Customers can transfer only from their own accounts.");
    }

    private static TransferResponse ToResponse(TransferReadModel transfer)
    {
        return new TransferResponse(
            transfer.Id,
            transfer.SourceAccountId,
            transfer.DestinationAccountId,
            transfer.Amount,
            transfer.Status,
            transfer.Description,
            transfer.OccurredOn);
    }

    private static class StatusCodes
    {
        public const int Created = 201;
    }
}
