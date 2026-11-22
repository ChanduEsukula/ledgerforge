using Npgsql;

namespace Banking.Infrastructure.Persistence;

/// <summary>
/// Normalizes Npgsql connection strings for remote serverless PostgreSQL (such as Neon Free)
/// so scale-to-zero wake-ups, idle connection pruning, and free-tier pool caps are handled
/// safely without altering local development/test connections or breaking explicit EF transactions.
/// Never logs or exposes credentials.
/// </summary>
public static class PostgresConnectionResilience
{
    public const int RemoteMinConnectTimeoutSeconds = 30;
    public const int RemoteDefaultCommandTimeoutSeconds = 30;
    public const int RemoteDefaultKeepAliveSeconds = 30;
    public const int RemoteDefaultIdleLifetimeSeconds = 60;
    public const int RemoteDefaultPruningIntervalSeconds = 10;
    public const int RemoteDefaultMaxPoolSize = 15;

    public static string NormalizeConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var host = builder.Host?.Trim() ?? string.Empty;

        if (IsLocalHost(host))
        {
            return connectionString;
        }

        // Enforce TLS for remote hosts if caller omitted explicit SslMode.
        if (builder.SslMode == SslMode.Prefer || builder.SslMode == SslMode.Allow || builder.SslMode == SslMode.Disable)
        {
            builder.SslMode = SslMode.Require;
        }

        if (builder.Timeout < RemoteMinConnectTimeoutSeconds)
        {
            builder.Timeout = RemoteMinConnectTimeoutSeconds;
        }

        if (builder.CommandTimeout is > 0 and < RemoteDefaultCommandTimeoutSeconds)
        {
            builder.CommandTimeout = RemoteDefaultCommandTimeoutSeconds;
        }

        if (builder.KeepAlive == 0)
        {
            builder.KeepAlive = RemoteDefaultKeepAliveSeconds;
        }

        if (builder.ConnectionIdleLifetime > RemoteDefaultIdleLifetimeSeconds || builder.ConnectionIdleLifetime == 0)
        {
            builder.ConnectionIdleLifetime = RemoteDefaultIdleLifetimeSeconds;
        }

        if (builder.ConnectionPruningInterval > RemoteDefaultPruningIntervalSeconds || builder.ConnectionPruningInterval == 0)
        {
            builder.ConnectionPruningInterval = RemoteDefaultPruningIntervalSeconds;
        }

        // Bound pool size when left at Npgsql's default (100) to stay safely inside Neon Free limits.
        if (builder.MaxPoolSize >= 100)
        {
            builder.MaxPoolSize = RemoteDefaultMaxPoolSize;
        }

        return builder.ConnectionString;
    }

    public static bool IsTransientConnectionFailure(Exception exception) =>
        exception is TimeoutException
            || (exception is NpgsqlException npgsqlEx && (npgsqlEx.IsTransient || npgsqlEx.InnerException is TimeoutException or System.IO.IOException or System.Net.Sockets.SocketException));

    private static bool IsLocalHost(string host) =>
        string.IsNullOrWhiteSpace(host)
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("postgres", StringComparison.OrdinalIgnoreCase)
        || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase);
}
