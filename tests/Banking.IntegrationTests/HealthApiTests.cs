using System.Net;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class HealthApiTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_return_live_health()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task should_return_ready_health_when_database_is_reachable()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task should_return_service_unavailable_on_ready_when_readiness_check_fails_while_live_remains_ok()
    {
        using var degradedHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddHealthChecks()
                    .AddCheck(
                        "simulated_unhealthy_dependency",
                        () => HealthCheckResult.Unhealthy("Simulated readiness failure"),
                        tags: ["ready"])));

        using var client = degradedHost.CreateClient();

        var liveResponse = await client.GetAsync("/health/live");
        var readyResponse = await client.GetAsync("/health/ready");

        liveResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        readyResponse.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }
}
