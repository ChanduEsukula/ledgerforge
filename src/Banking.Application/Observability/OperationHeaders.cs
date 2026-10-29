using System.Diagnostics;
using System.Text.Json;

namespace Banking.Application.Observability;

public static class OperationHeaders
{
    private static readonly string[] IdentifierHeaders =
        ["X-Operation-ID", "X-Request-ID", "X-Correlation-ID", "X-Causation-ID", "X-Message-ID"];

    public static Dictionary<string, string> Read(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(json) || json.Length > 4096)
            return result;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return result;
            foreach (var name in IdentifierHeaders)
            {
                if (document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    && OperationContext.ParseIdentifier(value.GetString()) is Guid id)
                    result[name] = id.ToString();
            }
            if (document.RootElement.TryGetProperty("traceparent", out var trace) && trace.ValueKind == JsonValueKind.String
                && TryParseParent(trace.GetString(), out _))
                result["traceparent"] = trace.GetString()!;
        }
        catch (JsonException)
        {
            // Older/unusable diagnostic headers must not poison a financial notification.
        }
        return result;
    }

    public static bool TryParseParent(string? value, out ActivityContext parent)
    {
        parent = default;
        return value is { Length: 55 } && value.StartsWith("00-", StringComparison.Ordinal)
            && value == value.ToLowerInvariant() && ActivityContext.TryParse(value, null, true, out parent);
    }
}
