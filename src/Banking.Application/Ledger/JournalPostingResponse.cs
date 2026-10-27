namespace Banking.Application.Ledger;

public sealed record JournalPostingResponse(
    Guid PostingId,
    Guid LedgerAccountId,
    Guid? BankingAccountId,
    string AccountType,
    string Direction,
    long AmountMinorUnits,
    decimal Amount,
    string Currency);
