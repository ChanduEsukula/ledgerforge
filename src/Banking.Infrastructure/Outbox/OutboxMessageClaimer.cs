using System.Data;
using Banking.Infrastructure.Persistence;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Banking.Infrastructure.Outbox;

public sealed class OutboxMessageClaimer(BankingDbContext dbContext, IOptions<OutboxDeliveryOptions>? options = null)
{
    private readonly OutboxDeliveryOptions policy = options?.Value ?? new();

    public async Task<OutboxMessageRecord?> ClaimNextAsync(
        CancellationToken cancellationToken)
    {
        var leaseToken = Guid.NewGuid();

        var connection = dbContext.Database.GetDbConnection();

        var shouldClose = connection.State != ConnectionState.Open;

        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            // Quarantine exhausted messages, including legacy records.
            const string cleanupSql = """
                UPDATE outbox_messages
                SET
                    status = @Failed,
                    lease_token = NULL,
                    lease_expires_at = NULL,
                    next_attempt_at = NULL,
                    error = 'Maximum delivery attempts exhausted'
                WHERE
                    (
                        status = @Pending
                        AND retry_count >= @MaxAttempts
                    )
                    OR
                    (
                        status = @Processing
                        AND retry_count >= @MaxAttempts
                        AND (
                            lease_expires_at IS NULL
                            OR lease_expires_at <= NOW()
                        )
                    );
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                cleanupSql,
                new
                {
                    Failed = OutboxStatus.Failed,
                    Pending = OutboxStatus.Pending,
                    Processing = OutboxStatus.Processing,
                    MaxAttempts = policy.MaxAttempts
                },
                cancellationToken: cancellationToken));

            // Atomically claim one eligible message.
            const string sql = """
                WITH candidate AS (
                    SELECT id
                    FROM outbox_messages
                    WHERE
                        (
                            status = @Pending
                            AND retry_count < @MaxAttempts
                            AND (
                                next_attempt_at IS NULL
                                OR next_attempt_at <= NOW()
                            )
                        )
                        OR
                        (
                            status = @Processing
                            AND retry_count < @MaxAttempts
                            AND (
                                lease_expires_at IS NULL
                                OR lease_expires_at <= NOW()
                            )
                        )
                    ORDER BY occurred_on, id
                    FOR UPDATE SKIP LOCKED
                    LIMIT 1
                )
                UPDATE outbox_messages AS message
                SET
                    status = @Processing,
                    lease_token = @LeaseToken,
                    lease_expires_at = NOW() + (@LeaseSeconds * INTERVAL '1 second'),
                    next_attempt_at = NULL,
                    retry_count = message.retry_count + 1
                FROM candidate
                WHERE message.id = candidate.id
                RETURNING
                    message.id AS "Id",
                    message.type AS "Type",
                    message.payload AS "Payload",
                    message.headers AS "Headers",
                    message.occurred_on AS "OccurredOn",
                    message.processed_on AS "ProcessedOn",
                    message.retry_count AS "RetryCount",
                    message.status AS "Status",
                    message.error AS "Error",
                    message.correlation_id AS "CorrelationId",
                    message.lease_token AS "LeaseToken",
                    message.lease_expires_at AS "LeaseExpiresAt",
                    message.next_attempt_at AS "NextAttemptAt";
                """;

            var command = new CommandDefinition(
                sql,
                new
                {
                    Pending = OutboxStatus.Pending,
                    Processing = OutboxStatus.Processing,
                    LeaseToken = leaseToken,
                    MaxAttempts = policy.MaxAttempts,
                    policy.LeaseSeconds
                },
                cancellationToken: cancellationToken);

            return await connection.QueryFirstOrDefaultAsync<OutboxMessageRecord>(
                command);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
