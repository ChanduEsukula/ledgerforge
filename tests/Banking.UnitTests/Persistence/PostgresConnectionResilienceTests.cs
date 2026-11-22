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
}
