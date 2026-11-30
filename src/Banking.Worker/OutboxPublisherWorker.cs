using System.Diagnostics;
using System.Text.Json;
using Banking.Application.Observability;
using Banking.Infrastructure.Outbox;
using MassTransit;

namespace Banking.Worker;

public sealed class OutboxPublisherWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxPublisherWorker> logger) : BackgroundService
{
    private const int BatchSize = 20;

    private static readonly TimeSpan PollInterval =
        TimeSpan.FromSeconds(5);

    private static readonly TimeSpan PublishTimeout =
        TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "LedgerForge outbox publisher started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await PublishPendingMessagesAsync(stoppingToken))
                {
                    // A full bounded batch may leave eligible work. Drain again without
                    // imposing the idle polling delay on an existing backlog.
                    continue;
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Outbox publisher iteration failed. Retrying.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation(
            "LedgerForge outbox publisher stopped.");
    }

    private async Task<bool> PublishPendingMessagesAsync(
        CancellationToken cancellationToken)
    {
        for (var index = 0; index < BatchSize; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var scope = scopeFactory.CreateScope();

            var claimer = scope.ServiceProvider
                .GetRequiredService<OutboxMessageClaimer>();

            var completion = scope.ServiceProvider
                .GetRequiredService<OutboxMessageCompletion>();

            var publishEndpoint = scope.ServiceProvider
                .GetRequiredService<IPublishEndpoint>();

            var message = await claimer.ClaimNextAsync(
                cancellationToken);

            if (message is null)
            {
                return false;
            }

            if (message.LeaseToken is not Guid leaseToken)
            {
                logger.LogError(
                    "Claimed outbox message {MessageId} has no lease token.",
                    message.Id);

                continue;
            }

            var headers = OperationHeaders.Read(message.Headers);
            headers.TryGetValue("traceparent", out var storedParent);
            OperationHeaders.TryParseParent(storedParent, out var parent);
            using var activity = OperationTelemetry.StartActivity("outbox.publish", parent, ActivityKind.Producer, useAmbientParent: false);
            var correlationId = message.CorrelationId != Guid.Empty ? message.CorrelationId : message.Id;
            headers["X-Correlation-ID"] = correlationId.ToString();
            headers["X-Message-ID"] = message.Id.ToString();
            headers.TryAdd("X-Request-ID", Guid.NewGuid().ToString());
            // Each delivery attempt is a new child span of the original producer context.
            headers["traceparent"] = activity.Id!;
            activity.SetTag("messaging.message.id", message.Id.ToString());
            activity.SetTag("ledgerforge.correlation_id", correlationId.ToString());
            activity.SetTag("ledgerforge.request_id", headers["X-Request-ID"]);
            activity.SetTag("ledgerforge.operation_id", headers.GetValueOrDefault("X-Operation-ID"));
            activity.SetTag("ledgerforge.delivery_attempt", message.RetryCount);
            using var logScope = logger.BeginScope(new Dictionary<string, object?>
            {
                ["MessageId"] = message.Id,
                ["OperationId"] = headers.GetValueOrDefault("X-Operation-ID"),
                ["CorrelationId"] = correlationId,
                ["RequestId"] = headers["X-Request-ID"],
                ["TraceId"] = activity.TraceId.ToHexString(),
                ["SpanId"] = activity.SpanId.ToHexString()
            });

            try
            {
                var messageType = Type.GetType(
                    message.Type,
                    throwOnError: true)
                    ?? throw new InvalidOperationException(
                        $"Outbox message type '{message.Type}' could not be resolved.");

                var payload = JsonSerializer.Deserialize(
                    message.Payload,
                    messageType,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
                    ?? throw new InvalidOperationException(
                        $"Outbox message '{message.Id}' payload could not be deserialized.");

                // Limit publishing to 30 seconds.
                // The PostgreSQL lease lasts 60 seconds.
                using var publishTimeout =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);

                publishTimeout.CancelAfter(PublishTimeout);

                await publishEndpoint.Publish(
                    payload,
                    messageType,
                    context =>
                    {
                        // Preserve the message identity across retries.
                        context.MessageId = message.Id;

                        context.CorrelationId = correlationId;
                        if (headers.TryGetValue("X-Causation-ID", out var causationId))
                            context.InitiatorId = Guid.Parse(causationId);
                        foreach (var header in headers)
                            context.Headers.Set(header.Key, header.Value);
                    },
                    publishTimeout.Token);

                // Mark the message processed only if this worker
                // still owns the PostgreSQL lease.
                var completed = await completion.MarkProcessedAsync(
                    message.Id,
                    leaseToken,
                    cancellationToken);

                if (!completed)
                {
                    logger.LogWarning(
                        "Outbox message {MessageId} was published, but its lease " +
                        "was no longer valid when marking it processed.",
                        message.Id);
                }
                else
                {
                    var lagMs = (DateTimeOffset.UtcNow - message.OccurredOn).TotalMilliseconds;
                    OperationMetrics.RecordOutboxPublished(message.RetryCount, lagMs);
                    logger.LogInformation(
                        "Published outbox message {MessageId}. Attempt {Attempt}.",
                        message.Id,
                        message.RetryCount);
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                // Application shutdown: leave the message leased.
                // It can be reclaimed after the lease expires.
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Failed publishing outbox message {MessageId}. Attempt {Attempt}.",
                    message.Id,
                    message.RetryCount);

                activity.SetStatus(ActivityStatusCode.Error);
                OperationMetrics.RecordOutboxFailure(message.RetryCount);
                var error = exception.Message;

                // Keep the error within the database column limit.
                if (error.Length > 3900)
                {
                    error = error[..3900];
                }

                // The claimer already incremented RetryCount.
                // Do not increment it again here.
                var recorded = await completion.MarkFailedAsync(
                    message.Id,
                    leaseToken,
                    message.RetryCount,
                    error,
                    cancellationToken);

                if (!recorded)
                {
                    logger.LogWarning(
                        "Could not record failure for outbox message {MessageId}; " +
                        "the lease may have expired.",
                        message.Id);
                }
            }
        }

        return true;
    }
}
