namespace Banking.Application.Ledger;

public sealed record PagedLedgerAccountEntriesResponse(
    Guid AccountId,
    Guid LedgerAccountId,
    string AccountType,
    string Currency,
    long NetBalanceMinorUnits,
    decimal NetBalance,
    int Page,
    int PageSize,
    int TotalEntries,
    IReadOnlyCollection<LedgerAccountEntryResponse> Entries);
