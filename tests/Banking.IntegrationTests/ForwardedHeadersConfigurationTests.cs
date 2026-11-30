using System.Net;
using Banking.Api.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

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
}
