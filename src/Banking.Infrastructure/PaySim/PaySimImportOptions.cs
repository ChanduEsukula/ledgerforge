namespace Banking.Infrastructure.PaySim;

public sealed class PaySimImportOptions
{
    public const string SectionName = "PaySimImport";

    public bool Enabled { get; set; } = false;
    public bool AllowNonLoopbackDatabase { get; set; } = false;
}
