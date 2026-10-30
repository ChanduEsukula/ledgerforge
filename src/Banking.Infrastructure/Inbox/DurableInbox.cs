using System.Data;
using System.Diagnostics;
using Banking.Application.Observability;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Inbox;

// A claim is durable before work starts. The work transaction locks the inbox row
// and commits its completion together with all local effects. No external I/O belongs in effect.
public sealed class DurableInbox(BankingDbContext db)
{
    public const int MaxAttempts = 5;
    public const int LeaseSeconds = 60;

    public async Task<InboxClaim?> ClaimAsync(InboxEnvelope envelope, CancellationToken cancellationToken)
    {
        Validate(envelope);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await SetTimeoutsAsync(cancellationToken);
        var token = Guid.NewGuid();
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inbox_messages
                (consumer, message_id, payload_sha256, operation_id, correlation_id, causation_id,
                 request_id, trace_parent, status, attempt_count, lease_token, lease_expires_at,
                 received_at, last_attempt_at)
            VALUES ({envelope.Consumer}, {envelope.MessageId}, {envelope.PayloadSha256}, {envelope.OperationId},
                {envelope.CorrelationId}, {envelope.CausationId}, {envelope.RequestId}, {envelope.TraceParent},
                'Processing', 1, {token}, clock_timestamp() + INTERVAL '60 seconds', clock_timestamp(), clock_timestamp())
            ON CONFLICT (consumer, message_id) DO NOTHING
            """, cancellationToken);
        if (inserted == 1)
        {
            await tx.CommitAsync(cancellationToken);
            return new InboxClaim(envelope, token, 1);
        }
        var record = await LockAsync(envelope, cancellationToken);
        Activity.Current?.SetTag("ledgerforge.inbox_attempt", record.AttemptCount);
        if (record.PayloadSha256 != envelope.PayloadSha256 || record.OperationId != envelope.OperationId)
            throw new InboxPermanentException("MessageIdentityConflict");
        if (record.Status == InboxStatus.Completed)
        {
            await tx.CommitAsync(cancellationToken);
            return null;
        }
        if (record.Status == InboxStatus.Failed)
            throw new InboxPermanentException("TerminalInboxFailure");
        // PostgreSQL wall time, not transaction-start NOW(), fences pauses and slow transactions.
        var busy = await db.InboxMessages.FromSqlInterpolated($"""
            SELECT * FROM inbox_messages WHERE consumer = {envelope.Consumer} AND message_id = {envelope.MessageId}
                AND status = 'Processing' AND lease_expires_at > clock_timestamp()
            """).AsNoTracking().AnyAsync(cancellationToken);
        if (busy)
            throw new InboxRetryableException("InboxBusy");
        if (record.AttemptCount >= MaxAttempts)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE inbox_messages SET status = 'Failed', lease_token = NULL, lease_expires_at = NULL,
                    last_error_code = 'AttemptsExhausted'
                WHERE consumer = {envelope.Consumer} AND message_id = {envelope.MessageId}
                """, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            throw new InboxPermanentException("AttemptsExhausted");
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE inbox_messages SET status = 'Processing', attempt_count = attempt_count + 1,
                lease_token = {token}, lease_expires_at = clock_timestamp() + INTERVAL '60 seconds',
                last_attempt_at = clock_timestamp(), last_error_code = NULL
            WHERE consumer = {envelope.Consumer} AND message_id = {envelope.MessageId}
            """, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return new InboxClaim(envelope, token, record.AttemptCount + 1);
    }

    public async Task<InboxOutcome> ProcessAsync(InboxEnvelope envelope, Func<CancellationToken, Task> effect,
        CancellationToken cancellationToken)
    {
        var claim = await ClaimAsync(envelope, cancellationToken);
        if (claim is null)
            return InboxOutcome.Duplicate;
        Activity.Current?.SetTag("ledgerforge.inbox_attempt", claim.AttemptCount);
        await ExecuteAsync(claim, effect, cancellationToken);
        return InboxOutcome.Completed;
    }

    public async Task ExecuteAsync(InboxClaim claim, Func<CancellationToken, Task> effect, CancellationToken cancellationToken)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTimeoutsAsync(cancellationToken);
            var record = await LockAsync(claim.Envelope, cancellationToken);
            if (record.Status != InboxStatus.Processing || record.LeaseToken != claim.Token
                || record.PayloadSha256 != claim.Envelope.PayloadSha256 || record.OperationId != claim.Envelope.OperationId
                || record.AttemptCount != claim.AttemptCount)
                throw new InboxRetryableException("LeaseLost");
            var owned = await db.InboxMessages.FromSqlInterpolated($"""
                SELECT * FROM inbox_messages WHERE consumer = {claim.Envelope.Consumer} AND message_id = {claim.Envelope.MessageId}
                    AND lease_token = {claim.Token} AND lease_expires_at > clock_timestamp()
                """).AsNoTracking().AnyAsync(cancellationToken);
            if (!owned)
                throw new InboxRetryableException("LeaseExpired");
            await effect(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            var completed = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE inbox_messages SET status = 'Completed', completed_at = clock_timestamp(),
                    lease_token = NULL, lease_expires_at = NULL, last_error_code = NULL
                WHERE consumer = {claim.Envelope.Consumer} AND message_id = {claim.Envelope.MessageId}
                    AND status = 'Processing' AND lease_token = {claim.Token} AND lease_expires_at > clock_timestamp()
                """, cancellationToken);
            if (completed != 1)
                throw new InboxRetryableException("LeaseExpired");
            await tx.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear(); // Leave the durable claim to expire on shutdown.
            throw;
        }
        catch (Exception error)
        {
            db.ChangeTracker.Clear();
            var terminal = error is InboxPermanentException || claim.AttemptCount >= MaxAttempts;
            var code = error is InboxPermanentException permanent ? permanent.Code
                : error is InboxRetryableException retryable ? retryable.Code : "ProcessingFailure";
            // Ownership predicate cannot overwrite a reclaimed or completed operation.
            var failed = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE inbox_messages SET status = {(terminal ? InboxStatus.Failed : InboxStatus.RetryableFailed)},
                    lease_token = NULL, lease_expires_at = NULL, last_error_code = {code}
                WHERE consumer = {claim.Envelope.Consumer} AND message_id = {claim.Envelope.MessageId}
                    AND status = 'Processing' AND lease_token = {claim.Token}
                """, cancellationToken);
            // Commit may have succeeded even when its confirmation was lost. Only a
            // durable matching completion is proof of success; never ACK an unknown outcome.
            if (failed == 0 && await db.InboxMessages.AsNoTracking().AnyAsync(i =>
                i.Consumer == claim.Envelope.Consumer && i.MessageId == claim.Envelope.MessageId
                && i.OperationId == claim.Envelope.OperationId && i.PayloadSha256 == claim.Envelope.PayloadSha256
                && i.Status == InboxStatus.Completed, cancellationToken))
                return;
            if (terminal)
                throw new InboxPermanentException(code);
            // Do not leak provider error text or payloads into MassTransit fault headers.
            throw new InboxRetryableException(code);
        }
    }

    // Terminal delivery records have a 90-day replay/collision window. The permanent
    // per-operation receipt remains the semantic duplicate guard after compaction.
    public Task<int> PruneTerminalAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync("""
        WITH expired AS (
            SELECT consumer, message_id FROM inbox_messages i
            WHERE consumer = 'transfer-audit-v1' AND (
                (status = 'Completed' AND completed_at < clock_timestamp() - INTERVAL '90 days'
                    AND EXISTS (SELECT 1 FROM transfer_audit_receipts r
                        WHERE r.transfer_id = i.operation_id AND r.payload_sha256 = i.payload_sha256))
                OR (status = 'Failed' AND last_attempt_at < clock_timestamp() - INTERVAL '90 days'))
            ORDER BY last_attempt_at LIMIT 1000 FOR UPDATE SKIP LOCKED
        )
        DELETE FROM inbox_messages i USING expired e
        WHERE i.consumer = e.consumer AND i.message_id = e.message_id
        """, ct);

    private Task<InboxMessageRecord> LockAsync(InboxEnvelope envelope, CancellationToken ct) =>
        db.InboxMessages.FromSqlInterpolated($"""
            SELECT * FROM inbox_messages WHERE consumer = {envelope.Consumer} AND message_id = {envelope.MessageId} FOR UPDATE
            """).AsNoTracking().SingleAsync(ct);

    private Task<int> SetTimeoutsAsync(CancellationToken ct) => db.Database.ExecuteSqlRawAsync(
        "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '20s'; SET LOCAL idle_in_transaction_session_timeout = '30s';", ct);

    private static void Validate(InboxEnvelope envelope)
    {
        if (string.IsNullOrWhiteSpace(envelope.Consumer) || envelope.Consumer.Length > 128 || envelope.MessageId == Guid.Empty
            || envelope.OperationId == Guid.Empty || envelope.CorrelationId == Guid.Empty
            || envelope.PayloadSha256 is not { Length: 64 } || envelope.PayloadSha256.Any(c => !char.IsAsciiHexDigitLower(c))
            || (envelope.TraceParent is not null && !OperationHeaders.TryParseParent(envelope.TraceParent, out _)))
            throw new InboxPermanentException("InvalidInboxEnvelope");
    }
}
