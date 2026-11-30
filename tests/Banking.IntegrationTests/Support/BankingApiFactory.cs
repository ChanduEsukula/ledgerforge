using System.Security.Cryptography;
using Banking.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace Banking.IntegrationTests.Support;

public sealed class BankingApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Allows browser tests to configure a directly hosted Kestrel factory.
    public Action<IWebHostBuilder>? ConfigureHost { get; init; }

    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("banking_api_tests")
        .WithUsername("banking")
        .WithPassword("banking")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:3-management-alpine")
        .WithUsername("guest")
        .WithPassword("guest")
        .Build();

    // Connection details for integration tests that start the real worker.
    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqHost => _rabbitMq.Hostname;

    public int RabbitMqPort => _rabbitMq.GetMappedPublicPort(5672);

    public string RabbitMqUsername => "guest";

    public string RabbitMqPassword => "guest";

    // Used only by a demonstration with its own disposable factory, never the shared fixture.
    internal Task StopBrokerAsync() => _rabbitMq.StopAsync();
    internal Task StartBrokerAsync() => _rabbitMq.StartAsync();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _postgres.StartAsync(),
            _redis.StartAsync(),
            _rabbitMq.StartAsync());

        using var scope = Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        await dbContext.Database.MigrateAsync();
    }

    public async Task<T> ExecuteDbContextAsync<T>(
        Func<BankingDbContext, Task<T>> operation)
    {
        using var scope = Services.CreateScope();

        var dbContext = scope.ServiceProvider
            .GetRequiredService<BankingDbContext>();

        return await operation(dbContext);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();

        await _rabbitMq.DisposeAsync();
        await _redis.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTests");

        builder.UseSetting(
            "ConnectionStrings:Postgres",
            _postgres.GetConnectionString());

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Postgres"] = _postgres.GetConnectionString(),

                    ["ConnectionStrings:Redis"] = _redis.GetConnectionString(),

                    ["RabbitMq:Host"] = _rabbitMq.Hostname,

                    ["RabbitMq:Port"] = _rabbitMq.GetMappedPublicPort(5672).ToString(),

                    ["RabbitMq:Username"] = "guest",

                    ["RabbitMq:Password"] = "guest",

                    ["Jwt:Issuer"] = "Banking.Api.IntegrationTests",

                    ["Jwt:Audience"] = "Banking.Api.IntegrationTests",

                    ["Jwt:SigningKey"] = _signingKey,

                    ["Jwt:AccessTokenMinutes"] = "15",

                    ["Jwt:RefreshTokenDays"] = "7",

                    ["Auth:PermitLimitPerMinute"] = "1000",

                    ["PaySimImport:Enabled"] = "true"
                });
        });

        ConfigureHost?.Invoke(builder);
    }
}
