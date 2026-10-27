namespace Banking.Application.Ledger;

public sealed record GetLedgerAccountEntriesQuery(
    Guid AccountId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Page,
    int PageSize,
    Guid RequesterUserId,
    string RequesterRole);
