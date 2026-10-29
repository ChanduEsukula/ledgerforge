namespace Banking.Infrastructure.PaySim;

public sealed class PaySimImportBatchRecord
{
    public Guid Id { get; set; }
    public string BatchKey { get; set; } = string.Empty;
    public string SourceFileName { get; set; } = string.Empty;
    public string DatasetSha256 { get; set; } = string.Empty;
    public string BootstrapMode { get; set; } = string.Empty;
    public int MaxRows { get; set; }
    public string Status { get; set; } = string.Empty;
    public int TotalParticipantsInitialized { get; set; }
    public long TotalBootstrapFundedMinorUnits { get; set; }
    public int TotalRowsProcessed { get; set; }
    public int CommittedTransferCount { get; set; }
    public int RejectedInsufficientFundsCount { get; set; }
    public int RejectedBusinessRuleCount { get; set; }
    public int SkippedUnsupportedCount { get; set; }
    public int InvalidRowCount { get; set; }
    public bool ReconciledAfterImport { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
}
