using System.Net;
using System.Text;
using Banking.Api.Ml;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

public sealed class MlProxyClientTests
{
    [Fact]
    public async Task ForwardGetAsync_RejectsNonAllowListedPath()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var client = CreateClient(handler, "https://ledgerforge-ml.internal", "secret-key");

        var act = () => client.ForwardGetAsync("api/v1/ml/../../admin", CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
        handler.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ForwardPostJsonAsync_Returns503WhenBaseUrlUnconfigured()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var client = CreateClient(handler, "", "");

        var result = await client.ForwardPostJsonAsync("api/v1/ml/fraud/predict", "{}", CancellationToken.None);

        result.StatusCode.Should().Be(503);
        handler.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ForwardPostJsonAsync_InjectsApiKeyServerSideAndRetriesColdStart503()
    {
        string? observedApiKey = null;
        Uri? observedUri = null;
        var handler = new StubHttpHandler((req, callIndex) =>
        {
            observedUri = req.RequestUri;
            observedApiKey = req.Headers.TryGetValues("X-API-Key", out var vals) ? vals.Single() : null;
            if (callIndex == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"fraud_probability":0.82,"risk_band":"High"}""", Encoding.UTF8, "application/json")
            });
        });

        var client = CreateClient(handler, "https://ledgerforge-ml.internal", "super-secret-ml-key", maxRetries: 2);
        var result = await client.ForwardPostJsonAsync("api/v1/ml/fraud/predict", """{"amount":500}""", CancellationToken.None);

        result.StatusCode.Should().Be(200);
        result.Body.Should().Contain("0.82");
        handler.CallCount.Should().Be(2);
        observedApiKey.Should().Be("super-secret-ml-key");
        observedUri.Should().Be(new Uri("https://ledgerforge-ml.internal/api/v1/ml/fraud/predict"));
    }

    [Fact]
    public async Task ForwardGetAsync_MapsUpstream401To502WithoutLeakingApiKey()
    {
        const string secret = "do-not-leak-ml-key";
        var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var client = CreateClient(handler, "https://ledgerforge-ml.internal", secret, maxRetries: 0);

        var result = await client.ForwardGetAsync("api/v1/ml/evaluation-artifacts", CancellationToken.None);

        result.StatusCode.Should().Be(502);
        result.Body.Should().NotContain(secret);
    }

    [Theory]
    [InlineData("ftp://internal-ml")]
    [InlineData("https://user:pass@internal-ml")]
    [InlineData("https://internal-ml?foo=bar")]
    [InlineData("not-a-uri")]
    public void MlServiceOptions_RejectsUnsafeBaseUrls(string unsafeUrl)
    {
        var opts = new MlServiceOptions { BaseUrl = unsafeUrl };
        opts.TryGetValidatedBaseUri(out _).Should().BeFalse();
    }

    private static MlProxyClient CreateClient(
        StubHttpHandler handler,
        string baseUrl,
        string apiKey,
        int maxRetries = 1)
    {
        var httpClient = new HttpClient(handler);
        var options = Options.Create(new MlServiceOptions
        {
            BaseUrl = baseUrl,
            ApiKey = apiKey,
            TimeoutSeconds = 10,
            MaxRetryAttempts = maxRetries
        });
        return new MlProxyClient(httpClient, options, NullLogger<MlProxyClient>.Instance);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return responder(request, CallCount);
        }
    }
}
