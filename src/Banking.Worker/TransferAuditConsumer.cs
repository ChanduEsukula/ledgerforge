using System.Diagnostics;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Infrastructure.Inbox;
using MassTransit;

namespace Banking.Worker;

public sealed class TransferAuditConsumer(DurableInbox inbox, TransferAuditHandler handler,
    ILogger<TransferAuditConsumer> logger) : IConsumer<TransferCompletedIntegrationEvent>
{
    public const string QueueName = "ledgerforge-transfer-audit-v1";

    public static void Configure(IRabbitMqReceiveEndpointConfigurator endpoint, IRegistrationContext registration)
    {
        endpoint.PrefetchCount = 16;
        endpoint.ConcurrentMessageLimit = 8;
        endpoint.UseMessageRetry(retry =>
        {
            retry.Ignore<InboxPermanentException>();
            // Last retry crosses the 60s claim lease after a process restart.
            retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60));
        });
        endpoint.ConfigureConsumer<TransferAuditConsumer>(registration);
    }

    public async Task Consume(ConsumeContext<TransferCompletedIntegrationEvent> context)
    {
        if (context.MessageId is not Guid id || id == Guid.Empty)
            throw new InboxPermanentException("MissingMessageId");
        var correlation = context.CorrelationId is Guid corr && corr != Guid.Empty ? corr : id;
        var request = OperationContext.ParseIdentifier(ReadHeader(context.Headers, "X-Request-ID", 36));
        var trace = ReadHeader(context.Headers, "traceparent", 55);
        if (!OperationHeaders.TryParseParent(trace, out var parent))
            trace = null;
        var envelope = new InboxEnvelope(TransferAuditHandler.ConsumerName, id,
            TransferAuditHandler.Fingerprint(context.Message), context.Message.TransferId,
            correlation, context.InitiatorId, request, trace);
        using var activity = OperationTelemetry.StartActivity("inbox.consume", parent, ActivityKind.Consumer, useAmbientParent: false);
        activity.SetTag("messaging.message.id", id.ToString());
        activity.SetTag("ledgerforge.operation_id", envelope.OperationId.ToString());
        activity.SetTag("ledgerforge.correlation_id", correlation.ToString());
        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageId"] = id,
            ["OperationId"] = envelope.OperationId,
            ["CorrelationId"] = correlation,
            ["TraceId"] = activity.TraceId.ToHexString(),
            ["SpanId"] = activity.SpanId.ToHexString()
        });
        var started = Stopwatch.GetTimestamp();
        try
        {
            var outcome = await inbox.ProcessAsync(envelope,
                ct => handler.VerifyAsync(context.Message, id, ct), context.CancellationToken);
            activity.SetTag("ledgerforge.inbox_status", outcome.ToString());
            OperationMetrics.RecordInboxOutcome(TransferAuditHandler.ConsumerName, outcome.ToString());
            logger.LogInformation("Inbox {InboxStatus}; consumer {Consumer}; attempt {Attempt}; latency {LatencyMs} ms.",
                outcome, TransferAuditHandler.ConsumerName, activity.GetTagItem("ledgerforge.inbox_attempt"), Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested) { throw; }
        catch (InboxPermanentException error)
        {
            activity.SetStatus(ActivityStatusCode.Error);
            OperationMetrics.RecordInboxOutcome(TransferAuditHandler.ConsumerName, "PermanentFailure");
            logger.LogWarning("Inbox terminal failure {Reason}; broker retry {RetryAttempt}.", error.Code, context.GetRetryAttempt());
            throw;
        }
        catch (Exception error)
        {
            activity.SetStatus(ActivityStatusCode.Error);
            OperationMetrics.RecordInboxOutcome(TransferAuditHandler.ConsumerName, "RetryableFailure");
            var reason = error is InboxRetryableException retryable ? retryable.Code : "InboxStorageUnavailable";
            logger.LogWarning("Inbox retryable failure {Reason}; broker retry {RetryAttempt}.", reason, context.GetRetryAttempt());
            throw new InboxRetryableException(reason);
        }
    }
    private static string? ReadHeader(Headers headers, string name, int limit) =>
        headers.TryGetHeader(name, out var value) && value is string text && text.Length <= limit ? text : null;

}
