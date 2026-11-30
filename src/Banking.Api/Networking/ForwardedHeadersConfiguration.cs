using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace Banking.Api.Networking;

/// <summary>
/// Configures the ASP.NET Core ForwardedHeaders trust boundary.
/// Never blindly trusts arbitrary internet clients (never clears KnownProxies/KnownIPNetworks
/// to 0.0.0.0/0). Supports explicit KnownProxies, explicit KnownNetworks (CIDR), and an
/// opt-in TrustPrivateNetworkProxies flag for managed cloud ingress proxies (such as Azure
/// Container Apps Envoy) that connect exclusively over private RFC1918 / RFC6598 subnets.
/// </summary>
public static class ForwardedHeadersConfiguration
{
    private static readonly string[] PrivateProxyCidrs =
    [
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16",
        "100.64.0.0/10",
        "fc00::/7"
    ];

    public static void Configure(ForwardedHeadersOptions options, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        var section = configuration.GetSection("ForwardedHeaders");

        var configuredProxies = section.GetSection("KnownProxies").Get<string[]>();
        if (configuredProxies is not null)
        {
            foreach (var rawIp in configuredProxies)
            {
                if (string.IsNullOrWhiteSpace(rawIp))
                {
                    continue;
                }

                if (!IPAddress.TryParse(rawIp.Trim(), out var proxyIp))
                {
                    throw new InvalidOperationException(
                        $"Invalid IP address '{rawIp}' configured in ForwardedHeaders:KnownProxies.");
                }

                options.KnownProxies.Add(proxyIp);
            }
        }

        var configuredNetworks = section.GetSection("KnownNetworks").Get<string[]>();
        if (configuredNetworks is not null)
        {
            foreach (var rawCidr in configuredNetworks)
            {
                if (string.IsNullOrWhiteSpace(rawCidr))
                {
                    continue;
                }

                if (!System.Net.IPNetwork.TryParse(rawCidr.Trim(), out var network))
                {
                    throw new InvalidOperationException(
                        $"Invalid CIDR network '{rawCidr}' configured in ForwardedHeaders:KnownNetworks.");
                }

                if (network.PrefixLength == 0)
                {
                    throw new InvalidOperationException(
                        "Wildcard CIDR (/0) is forbidden in ForwardedHeaders:KnownNetworks.");
                }

                options.KnownIPNetworks.Add(network);
            }
        }

        var trustPrivateNetworkProxies = bool.TryParse(
            section["TrustPrivateNetworkProxies"],
            out var configuredTrustPrivate) && configuredTrustPrivate;

        if (trustPrivateNetworkProxies)
        {
            foreach (var cidr in PrivateProxyCidrs)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
            }
        }
    }
}
