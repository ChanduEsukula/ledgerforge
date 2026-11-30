using System.Data;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Banking.Infrastructure.Observability;

internal sealed class OperationalReadService(
    BankingDbContext db,
    OperationContext operationContext,
    ILogger<OperationalReadService> logger) : IOperationalReadService
{
    public const int MaxManualOutboxReplays = 3;
    public async Task<PageResult<TransferHistoryItem>> TransfersAsync(Guid requesterId, string role, Guid? accountId,
        DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        if (from > to) throw new ArgumentException("from must be before to.");
        var query = db.TransfersReadModel.AsNoTracking().Where(x => role == UserRoles.Admin || x.OwnerUserId == requesterId);
        if (accountId.HasValue) query = query.Where(x => x.SourceAccountId == accountId || x.DestinationAccountId == accountId);
        if (from.HasValue) query = query.Where(x => x.OccurredOn >= from);
        if (to.HasValue) query = query.Where(x => x.OccurredOn <= to);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.OccurredOn).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var links = await db.TransferReversals.AsNoTracking().Where(x => ids.Contains(x.OriginalTransferId) || ids.Contains(x.CompensatingTransferId)).ToListAsync(ct);
        return new(page, pageSize, total, rows.Select(x => new TransferHistoryItem(
            new TransferResponse(x.Id, x.SourceAccountId, x.DestinationAccountId, x.Amount, x.Status, x.Description, x.OccurredOn),
            links.SingleOrDefault(r => r.OriginalTransferId == x.Id)?.CompensatingTransferId,
            links.SingleOrDefault(r => r.CompensatingTransferId == x.Id)?.OriginalTransferId)).ToArray());
    }
    public async Task<PageResult<DeliveryStatus>> OutboxAsync(string? status, Guid? correlationId, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        if (status is not (null or OutboxStatus.Pending or OutboxStatus.Processing or OutboxStatus.Processed or OutboxStatus.Failed))
            throw new ArgumentException("Unsupported outbox status.");
        var query = db.OutboxMessages.AsNoTracking();
        if (status is not null) query = query.Where(x => x.Status == status);
        if (correlationId.HasValue) query = query.Where(x => x.CorrelationId == correlationId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.OccurredOn).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return new(page, pageSize, total, rows.Select(ToDeliveryStatus).ToArray());
    }
    public async Task<DeliveryStatus> ReplayFailedOutboxMessageAsync(Guid messageId, Guid requestedBy, CancellationToken ct)
    {
        if (messageId == Guid.Empty)
            throw new ArgumentException("Outbox message ID is required.");
        if (requestedBy == Guid.Empty)
            throw new ArgumentException("Authenticated administrator ID is required.");

        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(ct);
        }

        OutboxMessageRecord? updatedRow;
        try
        {
            // Atomically requeue a Failed message while enforcing a bounded manual-replay cap
            // in jsonb headers (filtered out by OperationHeaders.Read before broker publication)
            // and returning the exact post-update row without a racy follow-up SELECT.
            const string sql = """
                UPDATE outbox_messages
                SET
                    status = @Pending,
                    retry_count = 0,
                    error = NULL,
                    processed_on = NULL,
                    lease_token = NULL,
                    lease_expires_at = NULL,
                    next_attempt_at = NULL,
                    headers = COALESCE(headers, '{}'::jsonb) || jsonb_build_object(
                        'X-Replay-Count', COALESCE((headers->>'X-Replay-Count')::int, 0) + 1,
                        'X-Last-Replayed-By', @RequestedBy,
                        'X-Last-Replayed-At', to_char(NOW() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')
                    )
                WHERE
                    id = @MessageId
                    AND status = @Failed
                    AND COALESCE((headers->>'X-Replay-Count')::int, 0) < @MaxManualReplays
                RETURNING
                    id AS "Id",
                    type AS "Type",
                    payload AS "Payload",
                    headers AS "Headers",
                    occurred_on AS "OccurredOn",
                    processed_on AS "ProcessedOn",
                    retry_count AS "RetryCount",
                    status AS "Status",
                    error AS "Error",
                    correlation_id AS "CorrelationId",
                    lease_token AS "LeaseToken",
                    lease_expires_at AS "LeaseExpiresAt",
                    next_attempt_at AS "NextAttemptAt";
                """;

            updatedRow = await connection.QueryFirstOrDefaultAsync<OutboxMessageRecord>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        MessageId = messageId,
                        Pending = OutboxStatus.Pending,
                        Failed = OutboxStatus.Failed,
                        MaxManualReplays = MaxManualOutboxReplays,
                        RequestedBy = requestedBy.ToString("D")
                    },
                    cancellationToken: ct));
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }

        if (updatedRow is null)
        {
            var existing = await db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(x => x.Id == messageId, ct)
                ?? throw new NotFoundException("Outbox message was not found.");
            if (existing.Status == OutboxStatus.Failed)
            {
                logger.LogWarning(
                    "Admin {OperatorUserId} replay rejected for outbox message {MessageId}; manual replay cap ({MaxManualReplays}) exhausted. CorrelationId {CorrelationId}.",
                    requestedBy,
                    messageId,
                    MaxManualOutboxReplays,
                    operationContext.CorrelationId);
                throw new ConflictException(
                    $"Maximum manual replay limit ({MaxManualOutboxReplays}) reached for this outbox message; inspect the payload before further intervention.");
            }

            logger.LogWarning(
                "Admin {OperatorUserId} replay rejected for outbox message {MessageId}; current status is {Status}. CorrelationId {CorrelationId}.",
                requestedBy,
                messageId,
                existing.Status,
                operationContext.CorrelationId);
            throw new ConflictException($"Only Failed outbox messages can be replayed; current status is '{existing.Status}'.");
        }

        OperationMetrics.RecordOutboxReplay();
        logger.LogInformation(
            "Admin {OperatorUserId} replayed failed outbox message {MessageId} back to Pending. CorrelationId {CorrelationId}.",
            requestedBy,
            messageId,
            operationContext.CorrelationId);
        return ToDeliveryStatus(updatedRow);
    }
    private static DeliveryStatus ToDeliveryStatus(OutboxMessageRecord x) => new(
        x.Id, ShortType(x.Type), x.Status, x.RetryCount, x.OccurredOn, x.ProcessedOn,
        x.NextAttemptAt, x.LeaseExpiresAt, x.Error is not null, x.CorrelationId);
    public async Task<PageResult<AccountAuditEvent>> AuditAsync(Guid accountId, Guid requesterId, string role, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        var account = await db.AccountsReadModel.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, ct)
            ?? throw new NotFoundException("Account was not found.");
        if (role != UserRoles.Admin && account.OwnerUserId != requesterId)
            throw new ForbiddenException("Customers can inspect only their own account audit history.");
        var query = db.EventStore.AsNoTracking().Where(x => x.AggregateId == accountId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.AggregateVersion).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return new(page, pageSize, total, rows.Select(x => new AccountAuditEvent(x.Id, x.AggregateVersion,
            ShortType(x.EventType), x.OccurredOn, x.CorrelationId)).ToArray());
    }
    private static string ShortType(string value) => value.Split(',')[0].Split('.').Last();
}
