namespace Banking.Infrastructure.Ledger;

public sealed class JournalEntryRecord
{
    public Guid Id { get; set; }
    public string OperationType { get; set; } = string.Empty;
    public Guid OperationId { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTimeOffset OccurredOn { get; set; }
}
