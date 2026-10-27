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

    [Fact]
    public void Should_create_append_only_reversal_that_inverts_postings_without_mutating_original()
    {
        var originalId = Guid.NewGuid();
        var reversalId = Guid.NewGuid();
        var original = JournalEntry.Create(
            originalId,
            [
                new JournalPosting(SourceAccount, PostingDirection.Debit, 125.50m, "USD"),
                new JournalPosting(DestinationAccount, PostingDirection.Credit, 125.50m, "USD")
            ]);

        var reversal = JournalEntry.CreateReversal(reversalId, original);

        Assert.False(original.IsReversal);
        Assert.Null(original.ReversesJournalEntryId);
        Assert.Equal(PostingDirection.Debit, original.Postings[0].Direction);
        Assert.Equal(PostingDirection.Credit, original.Postings[1].Direction);

        Assert.True(reversal.IsReversal);
        Assert.Equal(originalId, reversal.ReversesJournalEntryId);
        Assert.Equal(reversalId, reversal.Id);
        Assert.Equal(125.50m, reversal.TotalDebits);
        Assert.Equal(125.50m, reversal.TotalCredits);
        Assert.Equal(SourceAccount, reversal.Postings[0].AccountId);
        Assert.Equal(PostingDirection.Credit, reversal.Postings[0].Direction);
        Assert.Equal(DestinationAccount, reversal.Postings[1].AccountId);
        Assert.Equal(PostingDirection.Debit, reversal.Postings[1].Direction);
    }

    [Fact]
    public void Should_reject_invalid_reversal_arguments()
    {
        var originalId = Guid.NewGuid();
        var original = JournalEntry.Create(
            originalId,
            [
                new JournalPosting(SourceAccount, PostingDirection.Debit, 50m, "USD"),
                new JournalPosting(DestinationAccount, PostingDirection.Credit, 50m, "USD")
            ]);

        Assert.Throws<ArgumentException>(() => JournalEntry.CreateReversal(Guid.Empty, original));
        Assert.Throws<ArgumentException>(() => JournalEntry.CreateReversal(originalId, original));
        Assert.Throws<ArgumentNullException>(() => JournalEntry.CreateReversal(Guid.NewGuid(), null!));
    }
}
