namespace Banking.Infrastructure.PaySim;

public sealed class PaySimImportRowOutcomeRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public int SourceRowNumber { get; set; }
    public string RawRowSha256 { get; set; } = string.Empty;
    public int? Step { get; set; }
    public string? PaySimType { get; set; }
    public decimal? Amount { get; set; }
    public string? NameOrig { get; set; }
    public decimal? SourceOldBalanceOrig { get; set; }
    public decimal? SourceNewBalanceOrig { get; set; }
    public string? NameDest { get; set; }
    public decimal? SourceOldBalanceDest { get; set; }
    public decimal? SourceNewBalanceDest { get; set; }
    public bool? SourceIsFraud { get; set; }
    public bool? SourceIsFlaggedFraud { get; set; }
    public string OutcomeStatus { get; set; } = string.Empty;
    public string OutcomeReason { get; set; } = string.Empty;
    public Guid? TransferId { get; set; }
    public Guid? JournalEntryId { get; set; }
    public decimal? LedgerSourceBalanceAfter { get; set; }
    public decimal? LedgerDestBalanceAfter { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}
