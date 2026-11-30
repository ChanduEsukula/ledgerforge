using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
        var configuration = services.GetService<IConfiguration>();
        var directMigrationConnection = configuration is not null
            ? PostgresConnectionResilience.ResolveOptionalDirectMigrationConnectionString(configuration)
            : null;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(directMigrationConnection))
                {
                    var optionsBuilder = new DbContextOptionsBuilder<BankingDbContext>();
                    optionsBuilder.UseNpgsql(directMigrationConnection);
                    await using var directDbContext = new BankingDbContext(optionsBuilder.Options);
                    await directDbContext.Database.MigrateAsync(cancellationToken);
                    return;
                }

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
