using System.Globalization;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Banking.Infrastructure.Persistence;

/// <summary>
/// Normalizes Npgsql connection strings (both ADO.NET key-value format and PostgreSQL/Neon
/// postgresql:// URIs) for remote serverless PostgreSQL (such as Neon Free) so scale-to-zero
/// wake-ups, PgBouncer transaction pooling, idle connection pruning, and free-tier pool caps
/// are handled safely without altering local development/test connections or breaking explicit
/// EF transactions. Never logs or exposes credentials.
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

        var trimmed = connectionString.Trim();
        var isUri = IsPostgresUri(trimmed);
        var builder = isUri
            ? ParsePostgresUri(trimmed)
            : ParseKeyValueConnectionString(trimmed);

        var host = builder.Host?.Trim() ?? string.Empty;

        if (IsLocalHost(host))
        {
            return isUri ? builder.ConnectionString : connectionString;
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

        // Neon PgBouncer transaction-pooling endpoints (-pooler.) work best with NoResetOnClose=true
        // to avoid redundant DISCARD ALL round-trips, while keeping MaxAutoPrepare=0.
        if (IsPooledNeonHost(host))
        {
            builder.NoResetOnClose = true;
            builder.MaxAutoPrepare = 0;
        }

        return builder.ConnectionString;
    }

    /// <summary>
    /// Resolves the preferred connection string for schema migrations (direct/unpooled endpoint
    /// when configured via ConnectionStrings:PostgresDirect or ConnectionStrings:PostgresMigrations,
    /// falling back to ConnectionStrings:Postgres).
    /// </summary>
    public static string? ResolveOptionalDirectMigrationConnectionString(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return ResolveOptionalDirectMigrationConnectionString(
            configuration.GetConnectionString("PostgresDirect"),
            configuration.GetConnectionString("PostgresMigrations"));
    }

    public static string? ResolveOptionalDirectMigrationConnectionString(
        string? postgresDirect,
        string? postgresMigrations)
    {
        if (!string.IsNullOrWhiteSpace(postgresDirect))
        {
            return NormalizeConnectionString(postgresDirect);
        }

        if (!string.IsNullOrWhiteSpace(postgresMigrations))
        {
            return NormalizeConnectionString(postgresMigrations);
        }

        return null;
    }

    public static bool IsPooledNeonHost(string? host) =>
        !string.IsNullOrWhiteSpace(host)
        && host.Contains("-pooler.", StringComparison.OrdinalIgnoreCase);

    public static bool IsTransientConnectionFailure(Exception exception) =>
        exception is TimeoutException
            || (exception is NpgsqlException npgsqlEx && (npgsqlEx.IsTransient || npgsqlEx.InnerException is TimeoutException or System.IO.IOException or System.Net.Sockets.SocketException));

    private static readonly TimeSpan[] ReadColdStartRetryDelays =
    [
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(1500)
    ];

    /// <summary>
    /// Executes a strictly read-only, idempotent query with bounded retries on transient
    /// Neon scale-to-zero cold-start connection failures. NEVER use for financial writes
    /// (deposits, transfers, reversals, or ledger postings), which rely on client-supplied
    /// Idempotency-Key replay rather than blind DB retries.
    /// </summary>
    public static async Task<T> ExecuteReadWithColdStartRetryAsync<T>(
        Func<CancellationToken, Task<T>> readOperation,
        CancellationToken cancellationToken = default,
        TimeSpan[]? retryDelaysOverride = null)
    {
        ArgumentNullException.ThrowIfNull(readOperation);
        var delays = retryDelaysOverride ?? ReadColdStartRetryDelays;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await readOperation(cancellationToken);
            }
            catch (Exception ex) when (
                attempt < delays.Length
                && !cancellationToken.IsCancellationRequested
                && IsTransientConnectionFailure(ex))
            {
                await Task.Delay(delays[attempt], cancellationToken);
            }
        }
    }

    private static bool IsPostgresUri(string value) =>
        value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);

    private static NpgsqlConnectionStringBuilder ParseKeyValueConnectionString(string value)
    {
        try
        {
            return new NpgsqlConnectionStringBuilder(value);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("Invalid PostgreSQL connection string format.");
        }
    }

    private static NpgsqlConnectionStringBuilder ParsePostgresUri(string uriString)
    {
        if (!Uri.TryCreate(uriString, UriKind.Absolute, out var uri)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("Invalid PostgreSQL URI connection string.");
        }

        var database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("PostgreSQL URI connection string must specify a database name.");
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = database
        };

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var separatorIndex = uri.UserInfo.IndexOf(':');
            if (separatorIndex >= 0)
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo[..separatorIndex]);
                builder.Password = Uri.UnescapeDataString(uri.UserInfo[(separatorIndex + 1)..]);
            }
            else
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            var query = uri.Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eqIndex = pair.IndexOf('=');
                var rawKey = eqIndex >= 0 ? pair[..eqIndex] : pair;
                var rawVal = eqIndex >= 0 ? pair[(eqIndex + 1)..] : string.Empty;
                var key = Uri.UnescapeDataString(rawKey.Replace('+', ' ')).Trim().ToLowerInvariant();
                var val = Uri.UnescapeDataString(rawVal.Replace('+', ' ')).Trim();

                ApplyUriQueryParameter(builder, key, val);
            }
        }

        return builder;
    }

    private static void ApplyUriQueryParameter(NpgsqlConnectionStringBuilder builder, string key, string value)
    {
        switch (key)
        {
            case "sslmode":
                builder.SslMode = ParseSslMode(value);
                break;
            case "channel_binding":
                builder.ChannelBinding = ParseChannelBinding(value);
                break;
            case "connect_timeout":
            case "timeout":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout) && timeout >= 0)
                {
                    builder.Timeout = timeout;
                }
                break;
            case "command_timeout":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cmdTimeout) && cmdTimeout >= 0)
                {
                    builder.CommandTimeout = cmdTimeout;
                }
                break;
            case "application_name":
                builder.ApplicationName = value;
                break;
            case "search_path":
                builder.SearchPath = value;
                break;
            case "options":
                builder.Options = value;
                break;
            case "pooling":
                if (bool.TryParse(value, out var pooling))
                {
                    builder.Pooling = pooling;
                }
                break;
            case "minpoolsize":
            case "minimum pool size":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minPool) && minPool >= 0)
                {
                    builder.MinPoolSize = minPool;
                }
                break;
            case "maxpoolsize":
            case "maximum pool size":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxPool) && maxPool > 0)
                {
                    builder.MaxPoolSize = maxPool;
                }
                break;
        }
    }

    private static SslMode ParseSslMode(string value) =>
        value.ToLowerInvariant() switch
        {
            "disable" => SslMode.Disable,
            "allow" => SslMode.Allow,
            "prefer" => SslMode.Prefer,
            "require" => SslMode.Require,
            "verify-ca" or "verifyca" => SslMode.VerifyCA,
            "verify-full" or "verifyfull" => SslMode.VerifyFull,
            _ => throw new ArgumentException($"Unsupported PostgreSQL sslmode '{value}'.")
        };

    private static ChannelBinding ParseChannelBinding(string value) =>
        value.ToLowerInvariant() switch
        {
            "disable" => ChannelBinding.Disable,
            "prefer" => ChannelBinding.Prefer,
            "require" => ChannelBinding.Require,
            _ => throw new ArgumentException($"Unsupported PostgreSQL channel_binding '{value}'.")
        };

    private static bool IsLocalHost(string host) =>
        string.IsNullOrWhiteSpace(host)
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("postgres", StringComparison.OrdinalIgnoreCase)
        || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase);
}
