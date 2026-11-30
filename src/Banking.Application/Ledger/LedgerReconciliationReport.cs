namespace Banking.Application.Ledger;

public sealed record LedgerReconciliationReport(
    string Currency,
    int TotalJournalEntries,
    int TotalJournalPostings,
    int UnbalancedJournalEntries,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits,
    decimal TotalDebits,
    decimal TotalCredits,
    long ClearingAssetNetDebitMinorUnits,
    decimal ClearingAssetNetDebit,
    long CustomerLiabilityNetCreditMinorUnits,
    decimal CustomerLiabilityNetCredit,
    int TotalCustomerAccounts,
    int ReconciledCustomerAccounts,
    bool IsTrialBalanceBalanced,
    bool IsClearingBalancedWithCustomerLiabilities,
    bool AllCustomerAccountsReconciled,
    bool IsFullyReconciled,
    DateTimeOffset CheckedAt,
    IReadOnlyCollection<LedgerAccountBalanceDiscrepancy> Discrepancies)
{
    public IReadOnlyCollection<LedgerOperationDiscrepancy> OperationDiscrepancies { get; init; } = [];
}
