using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace RideShare.API.Configuration;

/// <summary>
/// Parses and applies <see cref="ForwardedHeadersOptions"/> proxy and CIDR network trust settings.
/// </summary>
public static class ForwardedHeadersConfiguration
{
    /// <summary>Configuration section for trusted proxy IP addresses.</summary>
    public const string KnownProxiesSection = "ForwardedHeaders:KnownProxies";

    /// <summary>Primary configuration section for trusted proxy CIDR networks.</summary>
    public const string KnownNetworksSection = "ForwardedHeaders:KnownNetworks";

    /// <summary>Alias configuration section matching <see cref="ForwardedHeadersOptions.KnownIPNetworks"/>.</summary>
    public const string KnownIpNetworksSection = "ForwardedHeaders:KnownIPNetworks";

    /// <summary>Validated proxy IP addresses and CIDR networks parsed from configuration.</summary>
    /// <param name="KnownProxies">Trusted proxy IP addresses.</param>
    /// <param name="KnownNetworks">Trusted proxy CIDR networks.</param>
    public sealed record ParsedSettings(
        IReadOnlyList<IPAddress> KnownProxies,
        IReadOnlyList<System.Net.IPNetwork> KnownNetworks);

    /// <summary>
    /// Parses and validates proxy IP addresses and CIDR networks from configuration.
    /// Throws <see cref="InvalidOperationException"/> if any non-empty entry is malformed.
    /// </summary>
    /// <param name="configuration">Application configuration root.</param>
    /// <returns>The parsed and deduplicated proxy and network trust settings.</returns>
    public static ParsedSettings Parse(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var knownProxies = new List<IPAddress>();
        var rawProxies = configuration.GetSection(KnownProxiesSection).Get<string[]>();
        if (rawProxies != null)
        {
            foreach (var rawProxy in rawProxies)
            {
                if (string.IsNullOrWhiteSpace(rawProxy))
                {
                    continue;
                }

                var trimmed = rawProxy.Trim();
                if (!IPAddress.TryParse(trimmed, out var ip))
                {
                    throw new InvalidOperationException(
                        $"Invalid proxy IP address '{trimmed}' in configuration section '{KnownProxiesSection}'.");
                }

                if (!knownProxies.Contains(ip))
                {
                    knownProxies.Add(ip);
                }
            }
        }

        var knownNetworks = new List<System.Net.IPNetwork>();
        ParseNetworksSection(configuration, KnownNetworksSection, knownNetworks);
        ParseNetworksSection(configuration, KnownIpNetworksSection, knownNetworks);

        return new ParsedSettings(knownProxies, knownNetworks);
    }

    /// <summary>
    /// Applies parsed proxy and CIDR network trust settings to <see cref="ForwardedHeadersOptions"/>.
    /// </summary>
    /// <param name="options">Forwarded headers options to configure.</param>
    /// <param name="settings">Pre-validated proxy and CIDR settings.</param>
    public static void Apply(ForwardedHeadersOptions options, ParsedSettings settings)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 2;

        foreach (var proxy in settings.KnownProxies)
        {
            if (!options.KnownProxies.Contains(proxy))
            {
                options.KnownProxies.Add(proxy);
            }
        }

        foreach (var network in settings.KnownNetworks)
        {
            if (!options.KnownIPNetworks.Contains(network))
            {
                options.KnownIPNetworks.Add(network);
            }
        }
    }

    private static void ParseNetworksSection(
        IConfiguration configuration,
        string sectionPath,
        List<System.Net.IPNetwork> destination)
    {
        var rawNetworks = configuration.GetSection(sectionPath).Get<string[]>();
        if (rawNetworks == null)
        {
            return;
        }

        foreach (var rawNetwork in rawNetworks)
        {
            if (string.IsNullOrWhiteSpace(rawNetwork))
            {
                continue;
            }

            var trimmed = rawNetwork.Trim();
            if (!System.Net.IPNetwork.TryParse(trimmed, out var network))
            {
                throw new InvalidOperationException(
                    $"Invalid CIDR network '{trimmed}' in configuration section '{sectionPath}'. Expected format '<ip>/<prefixLength>', e.g. '172.28.0.0/24'.");
            }

            if (!destination.Contains(network))
            {
                destination.Add(network);
            }
        }
    }
}