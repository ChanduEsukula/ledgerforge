namespace Banking.Application.Observability;

/// <summary>
/// Validates optional OpenTelemetry OTLP exporter endpoint configuration
/// (OTEL_EXPORTER_OTLP_ENDPOINT or Observability:OtlpEndpoint).
/// Fails fast on malformed endpoints while leaving local runs exporter-free when unset.
/// </summary>
public static class OtlpEndpointValidator
{
    public static Uri? ParseOptional(string? rawEndpoint)
    {
        if (string.IsNullOrWhiteSpace(rawEndpoint))
        {
            return null;
        }

        var trimmed = rawEndpoint.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException(
                "Observability OTLP endpoint must be an absolute http:// or https:// URI without embedded credentials.");
        }

        return uri;
    }
}
