using System.Diagnostics;
using Banking.Application.Abstractions.Persistence;
using Banking.Domain.ValueObjects;

namespace Banking.Application.Observability;

// Scoped to an HTTP request or DI scope. Never populated from business identity headers.
public sealed class OperationContext
{
    public Guid RequestId { get; private set; } = Guid.NewGuid();
    public Guid CorrelationId { get; private set; } = Guid.NewGuid();
    public Guid? OperationId { get; private set; }

    public void InitializeRequest(string? correlationId)
    {
        OperationId = null;
        RequestId = Guid.NewGuid();
        CorrelationId = ParseIdentifier(correlationId) ?? Guid.NewGuid();
    }

    public static Guid? ParseIdentifier(string? value) =>
        value is { Length: 36 } && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty ? id : null;

    public void SetOperation(Guid? operationId, Guid? correlationId = null)
    {
        OperationId = operationId;
        if (correlationId is Guid id && id != Guid.Empty)
            CorrelationId = id;
        Enrich(Activity.Current);
    }

    public Activity StartOperationActivity(string name)
    {
        // A CLI/demo scope can execute several commands. A rejected new command
        // must not retain the last successful command's business identity.
        OperationId = null;
        return StartActivity(name);
    }

    public Activity StartActivity(string name)
    {
        var activity = OperationTelemetry.StartActivity(name);
        Enrich(activity);
        return activity;
    }

    public void Enrich(Activity? activity)
    {
        activity?.SetTag("ledgerforge.request_id", RequestId.ToString());
        activity?.SetTag("ledgerforge.correlation_id", CorrelationId.ToString());
        activity?.SetTag("ledgerforge.operation_id", OperationId?.ToString());
    }

    public EventMetadata CreateMetadata(Guid userId) => new(
        CorrelationId, OperationId, new UserId(userId), OperationId, RequestId,
        Activity.Current?.TraceId.ToHexString(), Activity.Current?.SpanId.ToHexString(), Activity.Current?.Id);

    public Dictionary<string, string> CreateHeaders()
    {
        var headers = new Dictionary<string, string>
        {
            ["X-Request-ID"] = RequestId.ToString(),
            ["X-Correlation-ID"] = CorrelationId.ToString()
        };
        if (OperationId is Guid operationId)
        {
            headers["X-Operation-ID"] = operationId.ToString();
            headers["X-Causation-ID"] = operationId.ToString();
        }
        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C, Id: not null } activity)
            headers["traceparent"] = activity.Id;
        return headers;
    }
}

public static class OperationTelemetry
{
    public const string SourceName = "LedgerForge.Operations";
    public static readonly ActivitySource Source = new(SourceName);

    public static Activity StartActivity(string name, ActivityContext parent = default, ActivityKind kind = ActivityKind.Internal, bool useAmbientParent = true)
    {
        if (parent == default && useAmbientParent && Activity.Current is { } current)
            parent = current.Context;
        var isRoot = parent.TraceId == default || parent.SpanId == default;
        // Preserve only W3C identity/flags, never inherited tracestate or baggage.
        // An explicit context avoids a live Activity.Parent reference and its baggage.
        parent = new ActivityContext(parent.TraceId, parent.SpanId, parent.TraceFlags, string.Empty, parent.IsRemote);
        // Explicit empty parent + W3C format prevents a root from inheriting ambient context.
        var activity = isRoot
            ? Source.CreateActivity(name, kind, parentId: string.Empty, idFormat: ActivityIdFormat.W3C)?.Start()
            : Source.StartActivity(name, kind, parent);
        if (activity is not null)
            return activity;
        // Context-only fallback when sampling/listeners do not create an activity.
        activity = new Activity(name).SetIdFormat(ActivityIdFormat.W3C);
        activity.SetParentId(isRoot ? ActivityTraceId.CreateRandom() : parent.TraceId,
            isRoot ? default : parent.SpanId, isRoot ? ActivityTraceFlags.None : parent.TraceFlags);
        activity.TraceStateString = string.Empty;
        return activity.Start();
    }
}
