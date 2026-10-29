using Banking.Application.Ledger;

namespace Banking.Application.PaySim;

public sealed record PaySimImportBatchResult(
    Guid BatchId,
    string BatchKey,
    string SourceFileName,
    string DatasetSha256,
    PaySimBootstrapFundingMode BootstrapMode,
    string Status,
    int TotalParticipantsInitialized,
    long TotalBootstrapFundedMinorUnits,
    decimal TotalBootstrapFundedAmount,
    int TotalRowsProcessed,
    int CommittedTransferCount,
    int RejectedInsufficientFundsCount,
    int RejectedBusinessRuleCount,
    int SkippedUnsupportedCount,
    int InvalidRowCount,
    long PhaseADurationMs,
    long PhaseBDurationMs,
    long ReconciliationDurationMs,
    long TotalDurationMs,
    LedgerReconciliationReport Reconciliation);
