using Banking.Infrastructure.Persistence;
using FluentAssertions;
using Npgsql;

namespace Banking.UnitTests.Persistence;

public sealed class PostgresConnectionResilienceTests
{
    [Theory]
    [InlineData("Host=localhost;Port=5432;Database=banking_api;Username=banking;Password=banking")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=banking_api;Username=banking;Password=banking")]
    [InlineData("Host=postgres;Port=5432;Database=banking_api;Username=banking;Password=banking")]
    public void NormalizeConnectionString_LeavesLocalConnectionsUntouched(string localConnection)
    {
        var normalized = PostgresConnectionResilience.NormalizeConnectionString(localConnection);
        normalized.Should().Be(localConnection);
    }

    [Fact]
    public void NormalizeConnectionString_AppliesNeonResilienceDefaultsForRemoteHosts()
    {
        const string neonRaw = "Host=ep-example-123456.us-east-1.aws.neon.tech;Port=5432;Database=neondb;Username=lf_app;Password=fake-secret";

        var normalized = PostgresConnectionResilience.NormalizeConnectionString(neonRaw);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        builder.SslMode.Should().Be(SslMode.Require);
        builder.Timeout.Should().BeGreaterThanOrEqualTo(PostgresConnectionResilience.RemoteMinConnectTimeoutSeconds);
        builder.CommandTimeout.Should().BeGreaterThanOrEqualTo(PostgresConnectionResilience.RemoteDefaultCommandTimeoutSeconds);
        builder.KeepAlive.Should().Be(PostgresConnectionResilience.RemoteDefaultKeepAliveSeconds);
        builder.ConnectionIdleLifetime.Should().Be(PostgresConnectionResilience.RemoteDefaultIdleLifetimeSeconds);
        builder.ConnectionPruningInterval.Should().Be(PostgresConnectionResilience.RemoteDefaultPruningIntervalSeconds);
        builder.MaxPoolSize.Should().Be(PostgresConnectionResilience.RemoteDefaultMaxPoolSize);
        builder.NoResetOnClose.Should().BeFalse();
    }

    [Fact]
    public void NormalizeConnectionString_PreservesExplicitVerifyFullAndCustomPoolSize()
    {
        const string neonExplicit = "Host=ep-example-123456.us-east-1.aws.neon.tech;Database=neondb;Username=lf_app;Password=fake-secret;SslMode=VerifyFull;Maximum Pool Size=10;Timeout=45";

        var normalized = PostgresConnectionResilience.NormalizeConnectionString(neonExplicit);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        builder.SslMode.Should().Be(SslMode.VerifyFull);
        builder.MaxPoolSize.Should().Be(10);
        builder.Timeout.Should().Be(45);
    }

    [Fact]
    public void NormalizeConnectionString_ParsesNeonPooledPostgresqlUriWithEncodedCredentials()
    {
        const string neonUri = "postgresql://ledgerforge_runtime:p%40ss%3Aw%2Ford@ep-cool-rain-123456-pooler.us-east-1.aws.neon.tech/neondb?sslmode=verify-full&channel_binding=require";

        var normalized = PostgresConnectionResilience.NormalizeConnectionString(neonUri);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        builder.Host.Should().Be("ep-cool-rain-123456-pooler.us-east-1.aws.neon.tech");
        builder.Port.Should().Be(5432);
        builder.Database.Should().Be("neondb");
        builder.Username.Should().Be("ledgerforge_runtime");
        builder.Password.Should().Be("p@ss:w/ord");
        builder.SslMode.Should().Be(SslMode.VerifyFull);
        builder.ChannelBinding.Should().Be(ChannelBinding.Require);
        builder.NoResetOnClose.Should().BeTrue();
        builder.MaxAutoPrepare.Should().Be(0);
        builder.MaxPoolSize.Should().Be(PostgresConnectionResilience.RemoteDefaultMaxPoolSize);
    }

    [Fact]
    public void NormalizeConnectionString_ParsesDirectPostgresUriWithoutSettingNoResetOnClose()
    {
        const string directUri = "postgres://neondb_owner:secret123@ep-cool-rain-123456.us-east-1.aws.neon.tech:5432/neondb?sslmode=require&options=endpoint%3Dep-cool-rain-123456";

        var normalized = PostgresConnectionResilience.NormalizeConnectionString(directUri);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        builder.Host.Should().Be("ep-cool-rain-123456.us-east-1.aws.neon.tech");
        builder.Database.Should().Be("neondb");
        builder.SslMode.Should().Be(SslMode.Require);
        builder.Options.Should().Be("endpoint=ep-cool-rain-123456");
        builder.NoResetOnClose.Should().BeFalse();
    }

    [Fact]
    public void NormalizeConnectionString_MalformedUriDoesNotLeakPasswordInException()
    {
        const string secretPassword = "super-secret-neon-password-999";
        var malformedUri = $"postgresql://user:{secretPassword}@ep-example.us-east-1.aws.neon.tech/";

        var act = () => PostgresConnectionResilience.NormalizeConnectionString(malformedUri);

        act.Should().Throw<ArgumentException>()
            .Which.Message.Should().NotContain(secretPassword);
    }

    [Fact]
    public void ResolveOptionalDirectMigrationConnectionString_PrefersPostgresDirectOverMigrations()
    {
        var resolved = PostgresConnectionResilience.ResolveOptionalDirectMigrationConnectionString(
            postgresDirect: "postgresql://direct:pw@ep-direct.us-east-1.aws.neon.tech/neondb?sslmode=verify-full",
            postgresMigrations: "postgresql://mig:pw@ep-mig.us-east-1.aws.neon.tech/neondb?sslmode=require");

        resolved.Should().NotBeNull();
        var builder = new NpgsqlConnectionStringBuilder(resolved!);
        builder.Host.Should().Be("ep-direct.us-east-1.aws.neon.tech");
        builder.SslMode.Should().Be(SslMode.VerifyFull);
        builder.NoResetOnClose.Should().BeFalse();
    }

    [Fact]
    public void ResolveOptionalDirectMigrationConnectionString_FallsBackToMigrationsOrNull()
    {
        var fromMigrations = PostgresConnectionResilience.ResolveOptionalDirectMigrationConnectionString(
            postgresDirect: null,
            postgresMigrations: "postgresql://mig:pw@ep-mig.us-east-1.aws.neon.tech/neondb?sslmode=require");

        fromMigrations.Should().NotBeNull();
        new NpgsqlConnectionStringBuilder(fromMigrations!).Host.Should().Be("ep-mig.us-east-1.aws.neon.tech");

        PostgresConnectionResilience.ResolveOptionalDirectMigrationConnectionString(null, "  ")
            .Should().BeNull();
    }

    [Fact]
    public async Task ExecuteReadWithColdStartRetryAsync_RetriesTransientFailuresAndRecovers()
    {
        var attempts = 0;
        var result = await PostgresConnectionResilience.ExecuteReadWithColdStartRetryAsync(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new TimeoutException("Simulated Neon cold-start wake-up timeout.");
                }

                return Task.FromResult("recovered");
            },
            CancellationToken.None,
            [TimeSpan.Zero, TimeSpan.Zero]);

        result.Should().Be("recovered");
        attempts.Should().Be(3);
    }

    [Fact]
    public async Task ExecuteReadWithColdStartRetryAsync_DoesNotRetryNonTransientErrors()
    {
        var attempts = 0;
        var act = async () => await PostgresConnectionResilience.ExecuteReadWithColdStartRetryAsync<string>(
            _ =>
            {
                attempts++;
                throw new InvalidOperationException("Domain or logic error");
            },
            CancellationToken.None,
            [TimeSpan.Zero, TimeSpan.Zero]);

        await act.Should().ThrowAsync<InvalidOperationException>();
        attempts.Should().Be(1);
    }
}
