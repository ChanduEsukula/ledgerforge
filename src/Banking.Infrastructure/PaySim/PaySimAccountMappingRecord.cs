namespace Banking.Infrastructure.PaySim;

public sealed class PaySimAccountMappingRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public string PaySimParticipantId { get; set; } = string.Empty;
    public Guid OwnerUserId { get; set; }
    public Guid? BankingAccountId { get; set; }
    public string InitializationStatus { get; set; } = string.Empty;
    public int SourceFirstObservedRowNumber { get; set; }
    public decimal SourceFirstObservedBalance { get; set; }
    public decimal BootstrapFundedAmount { get; set; }
    public Guid? BootstrapDepositOperationId { get; set; }
    public Guid? BootstrapJournalEntryId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
