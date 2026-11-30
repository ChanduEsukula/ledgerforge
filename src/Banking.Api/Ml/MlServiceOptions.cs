namespace Banking.Api.Ml;

public sealed class MlServiceOptions
{
    public const string SectionName = "MlService";

    public string BaseUrl { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxRetryAttempts { get; set; } = 2;

    public int MaxRequestBodyBytes { get; set; } = 32_768;

    public int PermitLimitPerMinute { get; set; } = 30;

    public bool TryGetValidatedBaseUri(out Uri? baseUri)
    {
        baseUri = null;
        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(BaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme is not ("http" or "https"))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo)
            || !string.IsNullOrEmpty(parsed.Query)
            || !string.IsNullOrEmpty(parsed.Fragment))
        {
            return false;
        }

        baseUri = parsed;
        return true;
    }

    public int GetClampedTimeoutSeconds() => Math.Clamp(TimeoutSeconds, 5, 60);

    public int GetClampedMaxRetryAttempts() => Math.Clamp(MaxRetryAttempts, 0, 3);

    public int GetClampedMaxRequestBodyBytes() => Math.Clamp(MaxRequestBodyBytes, 1_024, 131_072);

    public int GetClampedPermitLimitPerMinute() => Math.Clamp(PermitLimitPerMinute, 1, 120);
}
