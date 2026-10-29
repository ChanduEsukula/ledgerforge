namespace Banking.Application.PaySim;

public sealed record PaySimImportCommand(
    string CsvFilePath,
    string BatchKey,
    PaySimBootstrapFundingMode BootstrapMode = PaySimBootstrapFundingMode.ZeroInitialBalance,
    int MaxRows = 1000);
