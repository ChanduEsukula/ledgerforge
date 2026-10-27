namespace Banking.Application.Ledger;

public sealed record LedgerAccountBalanceDiscrepancy(
    Guid AccountId,
    Guid? LedgerAccountId,
    long ProjectionBalanceMinorUnits,
    long EventStreamBalanceMinorUnits,
    long LedgerBalanceMinorUnits,
    string Reason);
