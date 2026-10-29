namespace Banking.Application.PaySim;

public enum PaySimRowOutcomeStatus
{
    Committed,
    RejectedInsufficientFunds,
    RejectedBusinessRule,
    SkippedUnsupportedType,
    InvalidRow
}
