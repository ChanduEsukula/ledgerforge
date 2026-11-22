using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.Infrastructure.Persistence;

public static class DatabaseMigrationExtensions
{
    private static readonly TimeSpan[] WakeupRetryDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4)
    ];

    public static async Task ApplyDatabaseMigrationsAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<BankingDbContext>();

                await dbContext.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception ex) when (
                attempt < WakeupRetryDelays.Length
                && PostgresConnectionResilience.IsTransientConnectionFailure(ex))
            {
                await Task.Delay(WakeupRetryDelays[attempt], cancellationToken);
            }
        }
    }
}
