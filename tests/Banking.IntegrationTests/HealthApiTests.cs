using System.Net;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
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
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task should_emit_security_headers_on_api_swagger_spa_and_static_assets()
    {
        var tempWebRoot = Path.Combine(Path.GetTempPath(), $"ledgerforge-webroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "assets"));
        await File.WriteAllTextAsync(Path.Combine(tempWebRoot, "index.html"), "<!doctype html><html><body><div id=\"root\"></div></body></html>");
        await File.WriteAllTextAsync(Path.Combine(tempWebRoot, "assets", "app.js"), "console.log('ok');");

        try
        {
            using var spaHost = factory.WithWebHostBuilder(builder => builder.UseWebRoot(tempWebRoot));
            using var client = spaHost.CreateClient();

            foreach (var path in new[]
            {
                "/",
                "/assets/app.js",
                "/swagger/v1/swagger.json",
                "/swagger/index.html",
                "/health/ready"
            })
            {
                using var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK, $"expected 200 OK for {path}");
                AssertSecurityHeaders(response);
            }

            // Unauthenticated API route (401) should still carry defensive security headers.
            using var apiResponse = await client.GetAsync("/api/v1/accounts");
            apiResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            AssertSecurityHeaders(apiResponse);
        }
        finally
        {
            Directory.Delete(tempWebRoot, recursive: true);
        }
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().ContainSingle("strict-origin-when-cross-origin");
        response.Headers.GetValues("Permissions-Policy").Should().ContainSingle("camera=(), microphone=(), geolocation=(), payment=()");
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

    [Fact]
    public async Task should_disable_swagger_endpoints_in_production_environment()
    {
        using var prodHost = factory.WithWebHostBuilder(builder =>
            builder.UseEnvironment("Production"));

        using var client = prodHost.CreateClient();

        var swaggerJson = await client.GetAsync("/swagger/v1/swagger.json");
        var swaggerUi = await client.GetAsync("/swagger/index.html");

        swaggerJson.StatusCode.Should().Be(HttpStatusCode.NotFound);
        swaggerUi.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
