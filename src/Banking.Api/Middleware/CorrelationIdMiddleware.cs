using System.Diagnostics;
using Banking.Application.Observability;
using Serilog.Context;

namespace Banking.Api.Middleware;

public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext context, OperationContext operation)
    {
        var values = context.Request.Headers[HeaderName];
        operation.InitializeRequest(values.Count == 1 ? values[0] : null);
        // Empty (not null) masks inherited tracestate on the ASP.NET server span too.
        // The console exporter includes that property, so the outbox allowlist alone is insufficient.
        if (Activity.Current is { } serverActivity)
        {
            serverActivity.TraceStateString = string.Empty;
            foreach (var baggage in serverActivity.Baggage.ToArray())
                serverActivity.SetBaggage(baggage.Key, null);
        }
        using var activity = operation.StartActivity("http.attempt");
        context.TraceIdentifier = operation.RequestId.ToString();
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = operation.CorrelationId.ToString();
            context.Response.Headers["X-Request-ID"] = operation.RequestId.ToString();
            context.Response.Headers["X-Trace-ID"] = activity.TraceId.ToHexString();
            if (operation.OperationId is Guid operationId)
                context.Response.Headers["X-Operation-ID"] = operationId.ToString();
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", operation.CorrelationId))
        using (LogContext.PushProperty("SpanId", activity.SpanId.ToHexString()))
        using (LogContext.PushProperty("RequestId", operation.RequestId))
        using (LogContext.PushProperty("TraceId", activity.TraceId.ToHexString()))
        {
            try
            {
                await next(context);
            }
            finally
            {
                operation.Enrich(activity);
            }
        }
    }
}
