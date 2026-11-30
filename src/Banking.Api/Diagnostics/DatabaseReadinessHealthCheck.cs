using Banking.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Banking.Api.Diagnostics;

public sealed class DatabaseReadinessHealthCheck(BankingDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);

                if (canConnect)
                {
                    return HealthCheckResult.Healthy("PostgreSQL database is reachable.");
                }

                if (attempt == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    continue;
                }

                return HealthCheckResult.Unhealthy("PostgreSQL database connection check returned false.");
            }
            catch (Exception ex) when (attempt == 0 && PostgresConnectionResilience.IsTransientConnectionFailure(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("PostgreSQL database connection check failed.", ex);
            }
        }

        return HealthCheckResult.Unhealthy("PostgreSQL database connection check failed.");
    }
}
