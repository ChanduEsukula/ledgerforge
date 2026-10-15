using System.Text.Json;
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

                        if (message.CorrelationId is Guid correlationId)
                        {
                            context.CorrelationId = correlationId;
                        }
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
