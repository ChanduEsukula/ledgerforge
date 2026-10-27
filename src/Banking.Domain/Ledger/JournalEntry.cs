namespace Banking.Domain.Ledger;

public sealed class JournalEntry
{
    private readonly IReadOnlyList<JournalPosting> postings;

    private JournalEntry(
        Guid id,
        IReadOnlyList<JournalPosting> postings,
        Guid? reversesJournalEntryId = null)
    {
        Id = id;
        this.postings = Array.AsReadOnly(postings.ToArray());
        ReversesJournalEntryId = reversesJournalEntryId;
    }

    public Guid Id { get; }

    public Guid? ReversesJournalEntryId { get; }

    public bool IsReversal => ReversesJournalEntryId.HasValue;

    public IReadOnlyList<JournalPosting> Postings => postings;

    public decimal TotalDebits =>
        postings.Where(p => p.Direction == PostingDirection.Debit).Sum(p => p.Amount);

    public decimal TotalCredits =>
        postings.Where(p => p.Direction == PostingDirection.Credit).Sum(p => p.Amount);

    public static JournalEntry Create(Guid id, IEnumerable<JournalPosting> postings)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Journal ID is required.", nameof(id));

        ArgumentNullException.ThrowIfNull(postings);

        var entries = postings.ToArray();

        if (entries.Length < 2)
            throw new ArgumentException("A journal requires at least two postings.", nameof(postings));

        if (entries.Select(p => p.AccountId).Distinct().Count() < 2)
            throw new ArgumentException("A journal requires postings across at least two distinct ledger accounts.", nameof(postings));

        if (entries.Select(p => p.Currency).Distinct(StringComparer.Ordinal).Count() != 1)
            throw new ArgumentException("Mixed currencies are not supported.", nameof(postings));

        var debits = entries.Where(p => p.Direction == PostingDirection.Debit).Sum(p => p.Amount);
        var credits = entries.Where(p => p.Direction == PostingDirection.Credit).Sum(p => p.Amount);

        if (debits == 0 || credits == 0 || debits != credits)
            throw new ArgumentException("Journal postings must balance.", nameof(postings));

        return new JournalEntry(id, entries);
    }

    public static JournalEntry CreateReversal(Guid id, JournalEntry original)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Journal ID is required.", nameof(id));

        ArgumentNullException.ThrowIfNull(original);

        if (id == original.Id)
            throw new ArgumentException(
                "Reversal journal ID must differ from the original journal ID.",
                nameof(id));

        var invertedPostings = original.Postings
            .Select(posting => posting.Invert())
            .ToArray();

        return new JournalEntry(id, invertedPostings, original.Id);
    }
}
