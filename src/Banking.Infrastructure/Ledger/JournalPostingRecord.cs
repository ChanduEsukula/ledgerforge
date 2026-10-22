namespace Banking.Infrastructure.Ledger;

public sealed class JournalPostingRecord
{
    public Guid Id { get; set; }
    public Guid JournalEntryId { get; set; }
    public Guid LedgerAccountId { get; set; }
    public string Direction { get; set; } = string.Empty;
    public long AmountMinorUnits { get; set; }
    public string Currency { get; set; } = "USD";
}
