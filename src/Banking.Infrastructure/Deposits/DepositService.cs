using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Application.Exceptions;
using Banking.Application.Messaging;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Domain.Accounts;
using Banking.Domain.Accounts.Events;
using Banking.Domain.Exceptions;
using Banking.Domain.ValueObjects;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Idempotency;
using Banking.Infrastructure.Ledger;
using Banking.Infrastructure.Observability;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Statements;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Deposits;

internal sealed class DepositService(
    BankingDbContext dbContext,
    IEventStore eventStore,
    IOutboxWriter outboxWriter,
    LedgerPoster ledgerPoster,
    OperationContext operationContext) : IDepositService
{
    private const string AggregateType = "Account";
    private const string OperationType = "Deposit";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<DepositResponse> DepositAsync(
        DepositMoneyCommand command,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = operationContext.StartOperationActivity("financial.deposit");
        try
        {
            EnsureIdempotencyKey(command.IdempotencyKey);
            var requestHash = RequestHasher.Hash(command);

            // Provisioning may own the transaction; ordinary calls retain their own boundary.
            await using var transaction = dbContext.Database.CurrentTransaction is null
                ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                : null;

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

                var replay = JsonSerializer.Deserialize<DepositResponse>(
                    existingRecord.ResponsePayload,
                    JsonOptions)
                    ?? throw new InvalidOperationException(
                        "Stored idempotency response could not be deserialized.");

                OperationResponseMetadata.Restore(existingRecord.ResponsePayload, operationContext);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                OperationMetrics.RecordIdempotencyReplay(OperationType);
                OperationMetrics.RecordFinancialOperation(OperationType, "replayed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return replay;
            }

            var locked = await AccountLocks.AcquireAsync(
                dbContext,
                [command.AccountId],
                cancellationToken);

            var accountReadModel = locked[command.AccountId];

            EnsureCanDeposit(
                accountReadModel,
                command.RequesterUserId,
                command.RequesterRole);

            var events = await eventStore.LoadAsync(
                new AccountId(command.AccountId),
                cancellationToken);

            var account = Account.Rehydrate(
                events.Select(envelope => envelope.Event));

            var expectedVersion = account.Version;
            var amount = Money.FromOperationAmount(command.Amount);

            account.Deposit(amount, command.Description);

            var operationId = Guid.NewGuid();
            operationContext.SetOperation(operationId);

            await eventStore.AppendAsync(
                account.Id,
                AggregateType,
                expectedVersion,
                account.UncommittedEvents,
                CreateMetadata(command.RequesterUserId),
                cancellationToken);

            accountReadModel.Balance = account.Balance.Amount;
            accountReadModel.Status = account.Status.ToString();
            accountReadModel.Version = account.Version;
            accountReadModel.UpdatedAt = account.UpdatedAt;

            var depositedEvent = account.UncommittedEvents
                .OfType<MoneyDeposited>()
                .Single();

            var response = new DepositResponse(
                account.Id.Value,
                depositedEvent.Amount.Amount,
                depositedEvent.BalanceAfter.Amount,
                depositedEvent.Description ?? string.Empty,
                depositedEvent.OccurredOn);

            await ledgerPoster.StageDepositJournalAsync(
                operationId,
                account.Id.Value,
                response.Amount,
                response.OccurredOn,
                cancellationToken);

            outboxWriter.Add(
                new MoneyDepositedIntegrationEvent(
                    response.AccountId,
                    response.Amount,
                    response.BalanceAfter,
                    response.Description,
                    response.OccurredOn),
                operationContext.CorrelationId);

            dbContext.StatementEntriesReadModel.Add(new StatementEntryReadModel
            {
                Id = Guid.NewGuid(),
                AccountId = account.Id.Value,
                OperationId = operationId,
                OperationType = OperationType,
                Direction = "Credit",
                Amount = response.Amount,
                BalanceAfter = response.BalanceAfter,
                Description = response.Description,
                OccurredOn = response.OccurredOn
            });

            dbContext.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                UserId = command.RequesterUserId,
                OperationType = OperationType,
                IdempotencyKey = command.IdempotencyKey,
                RequestHash = requestHash,
                ResponsePayload = OperationResponseMetadata.Serialize(response, operationContext).ToJsonString(JsonOptions),
                StatusCode = StatusCodes.Created,
                CreatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            account.ClearUncommittedEvents();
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

    private static void EnsureCanDeposit(
        AccountReadModel account,
        Guid requesterUserId,
        string requesterRole)
    {
        if (requesterRole == UserRoles.Admin
            || account.OwnerUserId == requesterUserId)
        {
            return;
        }

        throw new ForbiddenException(
            "Customers can deposit only into their own accounts.");
    }

    private static class StatusCodes
    {
        public const int Created = 201;
    }
}
