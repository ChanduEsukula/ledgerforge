using System.Text.Json;
using System.Text.Json.Nodes;
using Banking.Application.Observability;

namespace Banking.Infrastructure.Observability;

// These fields live only in the stored response, never the semantic request hash or API DTO.
internal static class OperationResponseMetadata
{
    public static JsonObject Serialize<T>(T response, OperationContext context)
    {
        var payload = JsonSerializer.SerializeToNode(response, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        payload["operationTrace"] = new JsonObject
        {
            ["operationId"] = context.OperationId?.ToString(),
            ["correlationId"] = context.CorrelationId.ToString()
        };
        return payload;
    }

    public static void Restore(string payload, OperationContext context, Guid? legacyOperationId = null)
    {
        using var document = JsonDocument.Parse(payload);
        if (document.RootElement.TryGetProperty("operationTrace", out var trace) && trace.ValueKind == JsonValueKind.Object)
        {
            var operationId = trace.TryGetProperty("operationId", out var op) && op.ValueKind == JsonValueKind.String
                ? OperationContext.ParseIdentifier(op.GetString()) : null;
            var correlationId = trace.TryGetProperty("correlationId", out var correlation) && correlation.ValueKind == JsonValueKind.String
                ? OperationContext.ParseIdentifier(correlation.GetString()) : null;
            context.SetOperation(operationId ?? legacyOperationId, correlationId);
        }
        else
        {
            context.SetOperation(legacyOperationId);
        }
    }
}
