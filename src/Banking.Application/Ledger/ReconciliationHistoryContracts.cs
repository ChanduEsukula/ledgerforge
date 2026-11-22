namespace Banking.Application.Ledger;

public sealed record ReconciliationRun(Guid Id, Guid RequestedBy, Guid CorrelationId, DateTimeOffset CreatedAt,
    LedgerReconciliationReport Report, IReadOnlyCollection<string> UnresolvedDiscrepancies,
    IReadOnlyCollection<string> ResolvedSincePreviousRun);
public sealed record ReconciliationRunSummary(Guid Id, DateTimeOffset CreatedAt, bool IsFullyReconciled,
    int UnresolvedCount, int ResolvedCount);
public sealed record PagedReconciliationRuns(int Page, int PageSize, int Total,
    IReadOnlyCollection<ReconciliationRunSummary> Items);
public interface IReconciliationHistoryService
{
    Task<ReconciliationRun> RunAsync(Guid requestedBy, CancellationToken cancellationToken);
    Task<ReconciliationRun> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<PagedReconciliationRuns> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
}
