namespace Banking.Infrastructure.PaySim;

public sealed record PaySimParsedRow(
    int SourceRowNumber,
    string RawLine,
    string RawRowSha256,
    bool IsValid,
    string? ErrorReason,
    int? Step,
    string? Type,
    decimal? Amount,
    string? NameOrig,
    decimal? OldBalanceOrig,
    decimal? NewBalanceOrig,
    string? NameDest,
    decimal? OldBalanceDest,
    decimal? NewBalanceDest,
    bool? IsFraud,
    bool? IsFlaggedFraud);
