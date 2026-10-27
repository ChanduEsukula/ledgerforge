namespace Banking.Domain.Ledger;

public sealed record JournalPosting
{
    public JournalPosting(
        Guid accountId,
        PostingDirection direction,
        decimal amount,
        string currency)
    {
        if (accountId == Guid.Empty)
            throw new ArgumentException("Account ID is required.", nameof(accountId));

        if (!Enum.IsDefined(direction))
            throw new ArgumentException("Invalid posting direction.", nameof(direction));

        if (amount <= 0 || amount != decimal.Round(amount, 2))
            throw new ArgumentException("Amount must be positive with at most two decimal places.", nameof(amount));

        if (currency != "USD")
            throw new ArgumentException("Only USD is supported in this version.", nameof(currency));

        AccountId = accountId;
        Direction = direction;
        Amount = amount;
        Currency = currency;
    }

    public Guid AccountId { get; }
    public PostingDirection Direction { get; }
    public decimal Amount { get; }
    public string Currency { get; }

    public JournalPosting Invert() =>
        new(
            AccountId,
            Direction == PostingDirection.Debit
                ? PostingDirection.Credit
                : PostingDirection.Debit,
            Amount,
            Currency);
}
