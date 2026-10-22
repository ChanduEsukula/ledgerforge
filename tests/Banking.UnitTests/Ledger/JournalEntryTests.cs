using Banking.Domain.Ledger;

namespace Banking.UnitTests.Ledger;

public sealed class JournalEntryTests
{
    private static readonly Guid SourceAccount = Guid.NewGuid();
    private static readonly Guid DestinationAccount = Guid.NewGuid();

    [Fact]
    public void Should_create_balanced_journal()
    {
        var entry = JournalEntry.Create(
            Guid.NewGuid(),
            [
                new JournalPosting(SourceAccount, PostingDirection.Debit, 100m, "USD"),
                new JournalPosting(DestinationAccount, PostingDirection.Credit, 100m, "USD")
            ]);

        Assert.Equal(2, entry.Postings.Count);
        Assert.Equal(100m, entry.TotalDebits);
        Assert.Equal(100m, entry.TotalCredits);
    }

    [Fact]
    public void Should_reject_unbalanced_journal()
    {
        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Create(
                Guid.NewGuid(),
                [
                    new JournalPosting(SourceAccount, PostingDirection.Debit, 100m, "USD"),
                    new JournalPosting(DestinationAccount, PostingDirection.Credit, 90m, "USD")
                ]));
    }

    [Fact]
    public void Should_reject_zero_amount()
    {
        Assert.Throws<ArgumentException>(() =>
            new JournalPosting(SourceAccount, PostingDirection.Debit, 0m, "USD"));
    }

    [Fact]
    public void Should_reject_fractional_cents()
    {
        Assert.Throws<ArgumentException>(() =>
            new JournalPosting(SourceAccount, PostingDirection.Debit, 10.001m, "USD"));
    }

    [Fact]
    public void Should_reject_mixed_currencies()
    {
        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Create(
                Guid.NewGuid(),
                [
                    new JournalPosting(SourceAccount, PostingDirection.Debit, 100m, "USD"),
                    new JournalPosting(DestinationAccount, PostingDirection.Credit, 100m, "EUR")
                ]));
    }

    [Fact]
    public void Should_reject_single_posting()
    {
        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Create(
                Guid.NewGuid(),
                [
                    new JournalPosting(SourceAccount, PostingDirection.Debit, 100m, "USD")
                ]));
    }

    [Fact]
    public void Should_reject_same_account_postings()
    {
        Assert.Throws<ArgumentException>(() =>
            JournalEntry.Create(
                Guid.NewGuid(),
                [
                    new JournalPosting(SourceAccount, PostingDirection.Debit, 100m, "USD"),
                    new JournalPosting(SourceAccount, PostingDirection.Credit, 100m, "USD")
                ]));
    }
}
