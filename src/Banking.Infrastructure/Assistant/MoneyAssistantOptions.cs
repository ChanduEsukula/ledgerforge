namespace Banking.Infrastructure.Assistant;

public sealed class MoneyAssistantOptions
{
    public const string SectionName = "MoneyAssistant";

    public bool Enabled { get; set; }

    public string Endpoint { get; set; } = "https://api.openai.com/v1/responses";

    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = "gpt-5-mini";

    public int MaxOutputTokens { get; set; } = 1200;

    public int TimeoutSeconds { get; set; } = 20;

    public int PermitLimitPerMinute { get; set; } = 15;
}
