namespace Banking.Infrastructure.Ledger;

public sealed class LedgerAccountRecord
{
    public Guid Id { get; set; }
    public Guid? BankingAccountId { get; set; }
    public string AccountType { get; set; } = string.Empty;
    public string Currency { get; set; } = "USD";
    public DateTimeOffset CreatedAt { get; set; }
}
