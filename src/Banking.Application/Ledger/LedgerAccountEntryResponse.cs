namespace Banking.Application.Ledger;

public sealed record LedgerAccountEntryResponse(
    Guid PostingId,
    Guid JournalEntryId,
    string OperationType,
    Guid OperationId,
    string Direction,
    long AmountMinorUnits,
    decimal Amount,
    string Currency,
    DateTimeOffset OccurredOn);
