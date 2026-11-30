using Banking.Application.Transfers;

namespace Banking.Application.Observability;

public sealed record PageResult<T>(int Page, int PageSize, int Total, IReadOnlyCollection<T> Items);
public sealed record TransferHistoryItem(TransferResponse Transfer, Guid? ReversedByTransferId, Guid? ReversesTransferId);
public sealed record DeliveryStatus(Guid MessageId, string EventType, string Status, int Attempts,
    DateTimeOffset OccurredOn, DateTimeOffset? ProcessedOn, DateTimeOffset? NextAttemptAt,
    DateTimeOffset? LeaseExpiresAt, bool HasError, Guid CorrelationId);
public sealed record AccountAuditEvent(Guid EventId, int Version, string EventType, DateTimeOffset OccurredOn, Guid CorrelationId);

public interface IOperationalReadService
{
    Task<PageResult<TransferHistoryItem>> TransfersAsync(Guid requesterId, string role, Guid? accountId,
        DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken cancellationToken);
    Task<PageResult<DeliveryStatus>> OutboxAsync(string? status, Guid? correlationId, int page, int pageSize, CancellationToken cancellationToken);
    Task<DeliveryStatus> ReplayFailedOutboxMessageAsync(Guid messageId, Guid requestedBy, CancellationToken cancellationToken);
    Task<PageResult<AccountAuditEvent>> AuditAsync(Guid accountId, Guid requesterId, string role,
        int page, int pageSize, CancellationToken cancellationToken);
}
