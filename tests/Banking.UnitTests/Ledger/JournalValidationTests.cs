using Banking.Domain.Ledger;

namespace Banking.UnitTests.Ledger;

public sealed class JournalValidationTests
{
    [Fact]
    public void Should_reject_empty_account_id()
    {
        Assert.Throws<ArgumentException>(() =>
            new JournalPosting(Guid.Empty, PostingDirection.Debit, 10m, "USD"));
    }

    [Fact]
    public void Should_reject_invalid_direction()
    {
        Assert.Throws<ArgumentException>(() =>
            new JournalPosting(Guid.NewGuid(), (PostingDirection)99, 10m, "USD"));
    }

    [Fact]
    public void Should_reject_empty_journal_id()
    {
        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Create(
                Guid.Empty,
                [
                    new JournalPosting(Guid.NewGuid(), PostingDirection.Debit, 10m, "USD"),
                    new JournalPosting(Guid.NewGuid(), PostingDirection.Credit, 10m, "USD")
                ]));
    }

    [Fact]
    public void Should_not_allow_mutation_through_original_posting_collection()
    {
        var source = new List<JournalPosting>
        {
            new(Guid.NewGuid(), PostingDirection.Debit, 10m, "USD"),
            new(Guid.NewGuid(), PostingDirection.Credit, 10m, "USD")
        };

        var entry = JournalEntry.Create(Guid.NewGuid(), source);
        source.Clear();

        Assert.Equal(2, entry.Postings.Count);
        Assert.Equal(10m, entry.TotalDebits);
        Assert.Equal(10m, entry.TotalCredits);
    }

    [Fact]
    public void Should_reject_negative_posting_amount()
    {
        Assert.Throws<ArgumentException>(() =>
            new JournalPosting(Guid.NewGuid(), PostingDirection.Credit, -10m, "USD"));
    }
}
