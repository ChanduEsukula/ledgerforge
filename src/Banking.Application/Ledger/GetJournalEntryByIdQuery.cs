namespace Banking.Application.Ledger;

public sealed record GetJournalEntryByIdQuery(
    Guid JournalEntryId,
    Guid RequesterUserId,
    string RequesterRole);
