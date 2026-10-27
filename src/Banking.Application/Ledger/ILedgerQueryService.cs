namespace Banking.Application.Ledger;

public interface ILedgerQueryService
{
    Task<PagedLedgerAccountEntriesResponse> GetAccountEntriesAsync(
        GetLedgerAccountEntriesQuery query,
        CancellationToken cancellationToken = default);

    Task<JournalEntryResponse> GetJournalEntryByIdAsync(
        GetJournalEntryByIdQuery query,
        CancellationToken cancellationToken = default);

    Task<LedgerReconciliationReport> VerifyReconciliationAsync(
        CancellationToken cancellationToken = default);
}
