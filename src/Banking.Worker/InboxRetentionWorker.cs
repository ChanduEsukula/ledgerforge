using Banking.Infrastructure.Inbox;

namespace Banking.Worker;

public sealed class InboxRetentionWorker(IServiceScopeFactory scopes, ILogger<InboxRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                int removed;
                do
                {
                    using var scope = scopes.CreateScope();
                    removed = await scope.ServiceProvider.GetRequiredService<DurableInbox>().PruneTerminalAsync(stoppingToken);
                    if (removed > 0)
                        logger.LogInformation("Pruned {Count} expired terminal transfer-audit delivery records.", removed);
                } while (removed == 1000 && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception)
            {
                logger.LogWarning("Inbox retention sweep failed; retrying next hour.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
