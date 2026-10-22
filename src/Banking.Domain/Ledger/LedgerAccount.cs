namespace Banking.Domain.Ledger;

public sealed class LedgerAccount
{
    public static readonly Guid SimulatedUsdClearingAccountId =
        new("00000000-0000-0000-0000-000000000001");

    private LedgerAccount(
        Guid id,
        Guid? bankingAccountId,
        LedgerAccountType accountType,
        string currency)
    {
        Id = id;
        BankingAccountId = bankingAccountId;
        AccountType = accountType;
        Currency = currency;
    }

    public Guid Id { get; }

    public Guid? BankingAccountId { get; }

    public LedgerAccountType AccountType { get; }

    public string Currency { get; }

    public static LedgerAccount ForCustomer(Guid id, Guid bankingAccountId)
    {
        if (id == Guid.Empty || bankingAccountId == Guid.Empty)
            throw new ArgumentException("Account identifiers cannot be empty.");

        return new LedgerAccount(
            id,
            bankingAccountId,
            LedgerAccountType.Liability,
            "USD");
    }

    public static LedgerAccount ForSimulatedClearing(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Account identifier cannot be empty.", nameof(id));

        return new LedgerAccount(
            id,
            null,
            LedgerAccountType.Asset,
            "USD");
    }
}
