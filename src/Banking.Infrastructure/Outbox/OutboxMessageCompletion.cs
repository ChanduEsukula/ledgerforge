using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Banking.Infrastructure.Outbox;

public sealed class OutboxMessageCompletion(BankingDbContext dbContext, IOptions<OutboxDeliveryOptions>? options = null)
{
    private readonly OutboxDeliveryOptions policy = options?.Value ?? new();

    public async Task<bool> MarkProcessedAsync(
        Guid messageId,
        Guid leaseToken,
        CancellationToken cancellationToken)
    {
        var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE outbox_messages
            SET
                status = {OutboxStatus.Processed},
                processed_on = NOW(),
                lease_token = NULL,
                lease_expires_at = NULL,
                next_attempt_at = NULL,
                error = NULL
            WHERE
                id = {messageId}
                AND status = {OutboxStatus.Processing}
                AND lease_token = {leaseToken}
                AND lease_expires_at > NOW()
            """, cancellationToken);

        return updated == 1;
    }

    public async Task<bool> MarkFailedAsync(
        Guid messageId,
        Guid leaseToken,
        int attemptCount,
        string error,
        CancellationToken cancellationToken)
    {
        var finalFailure = attemptCount >= policy.MaxAttempts;

        var nextStatus = finalFailure
            ? OutboxStatus.Failed
            : OutboxStatus.Pending;

        var retryDelaySeconds = Math.Min(
            policy.MaxRetryDelaySeconds,
            (int)Math.Pow(2, Math.Clamp(attemptCount, 0, 20)));

        var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE outbox_messages
            SET
                status = {nextStatus},
                error = {error},
                lease_token = NULL,
                lease_expires_at = NULL,
                next_attempt_at = CASE
                    WHEN {finalFailure} THEN NULL
                    ELSE NOW() + ({retryDelaySeconds} * INTERVAL '1 second')
                END
            WHERE
                id = {messageId}
                AND status = {OutboxStatus.Processing}
                AND lease_token = {leaseToken}
                AND lease_expires_at > NOW()
                AND retry_count = {attemptCount}
            """, cancellationToken);

        return updated == 1;
    }
}
