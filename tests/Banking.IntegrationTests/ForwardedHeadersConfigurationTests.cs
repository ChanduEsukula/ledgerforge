using System.Net;
using Banking.Api.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

public sealed class ForwardedHeadersConfigurationTests
{
    [Fact]
    public void Configure_DefaultsToLoopbackOnlyWithoutTrustingPrivateOrWildcardProxies()
    {
        var config = new ConfigurationBuilder().Build();
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersConfiguration.Configure(options, config);

        Assert.Equal(1, options.ForwardLimit);
        Assert.DoesNotContain(options.KnownIPNetworks, n => n.BaseAddress.Equals(IPAddress.Parse("10.0.0.0")));
    }

    [Fact]
    public void Configure_AddsPrivateProxyCidrsOnlyWhenExplicitlyEnabled()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:TrustPrivateNetworkProxies"] = "true"
            })
            .Build();
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersConfiguration.Configure(options, config);

        Assert.Equal(1, options.ForwardLimit);
        Assert.Contains(options.KnownIPNetworks, n => n.Equals(System.Net.IPNetwork.Parse("10.0.0.0/8")));
        Assert.Contains(options.KnownIPNetworks, n => n.Equals(System.Net.IPNetwork.Parse("100.64.0.0/10")));
        Assert.Contains(options.KnownIPNetworks, n => n.Equals(System.Net.IPNetwork.Parse("172.16.0.0/12")));
    }

    [Fact]
    public void Configure_RejectsWildcardCidrAndInvalidProxyIps()
    {
        var wildcardConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownNetworks:0"] = "0.0.0.0/0"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() =>
            ForwardedHeadersConfiguration.Configure(new ForwardedHeadersOptions(), wildcardConfig));

        var badIpConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "not-an-ip"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() =>
            ForwardedHeadersConfiguration.Configure(new ForwardedHeadersOptions(), badIpConfig));
    }

    [Fact]
    public async Task Middleware_IgnoresSpoofedForwardedForFromUntrustedPublicClient_AndExtractsSingleHopFromPrivateProxy()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:TrustPrivateNetworkProxies"] = "true"
            })
            .Build();
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersConfiguration.Configure(options, config);

        var middleware = new ForwardedHeadersMiddleware(
            _ => Task.CompletedTask,
            NullLoggerFactory.Instance,
            Options.Create(options));

        // 1. Direct untrusted public IP attempting to spoof X-Forwarded-For -> MUST be ignored.
        var spoofedCtx = new DefaultHttpContext();
        spoofedCtx.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.50");
        spoofedCtx.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        await middleware.Invoke(spoofedCtx);
        Assert.Equal(IPAddress.Parse("203.0.113.50"), spoofedCtx.Connection.RemoteIpAddress);

        // 2. Trusted private ACA Envoy proxy forwarding a chained spoofed header:
        //    "1.2.3.4, 198.51.100.1" -> ForwardLimit=1 MUST extract ONLY rightmost 198.51.100.1.
        var proxiedCtx = new DefaultHttpContext();
        proxiedCtx.Connection.RemoteIpAddress = IPAddress.Parse("10.42.0.5");
        proxiedCtx.Request.Headers["X-Forwarded-For"] = "1.2.3.4, 198.51.100.1";
        await middleware.Invoke(proxiedCtx);
        Assert.Equal(IPAddress.Parse("198.51.100.1"), proxiedCtx.Connection.RemoteIpAddress);
    }
}
