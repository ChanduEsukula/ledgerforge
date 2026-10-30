namespace Banking.Infrastructure.Inbox;

public sealed class InboxMessageRecord
{
    public string Consumer { get; set; } = string.Empty;
    public Guid MessageId { get; set; }
    public string PayloadSha256 { get; set; } = string.Empty;
    public Guid OperationId { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? CausationId { get; set; }
    public Guid? RequestId { get; set; }
    public string? TraceParent { get; set; }
    public string Status { get; set; } = InboxStatus.Processing;
    public int AttemptCount { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset LastAttemptAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? LastErrorCode { get; set; }
}

public static class InboxStatus
{
    public const string Processing = "Processing";
    public const string Completed = "Completed";
    public const string RetryableFailed = "RetryableFailed";
    public const string Failed = "Failed";
}

public sealed class InboxPermanentException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed class InboxRetryableException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed record InboxEnvelope(
    string Consumer, Guid MessageId, string PayloadSha256, Guid OperationId,
    Guid CorrelationId, Guid? CausationId = null, Guid? RequestId = null, string? TraceParent = null);

public sealed record InboxClaim(InboxEnvelope Envelope, Guid Token, int AttemptCount);

public enum InboxOutcome { Completed, Duplicate }
