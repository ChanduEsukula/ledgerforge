namespace Banking.Application.Ledger;

public sealed record JournalEntryResponse(
    Guid JournalEntryId,
    string OperationType,
    Guid OperationId,
    string Currency,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits,
    decimal TotalDebits,
    decimal TotalCredits,
    bool IsBalanced,
    DateTimeOffset OccurredOn,
    IReadOnlyCollection<JournalPostingResponse> Postings);
