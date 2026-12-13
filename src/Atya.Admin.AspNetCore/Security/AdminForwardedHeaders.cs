using System.Net;
using System.Net.Sockets;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace Atya.Admin;

/// <summary>Turns <c>Admin:ForwardedHeaders</c> into the framework's options.</summary>
internal static class AdminForwardedHeaders
{
    /// <summary>The middleware options, or <see langword="null"/> when forwarded headers are off.</summary>
    /// <exception cref="AdminConfigurationException">ADM0024: no trusted proxy, or a malformed address or network.</exception>
    public static ForwardedHeadersOptions? Create(AdminForwardedHeadersOptions settings)
    {
        if (!settings.Enabled)
        {
            return null;
        }

        // Never XForwardedHost: links use Admin:PublicBaseUrl.
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = Math.Max(1, settings.ForwardLimit),
        };

        // The framework trusts loopback by default; here only what is configured is trusted.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        IPAddress[] proxies = [.. settings.KnownProxies.Select(ParseProxy)];
        System.Net.IPNetwork[] networks = [.. settings.KnownNetworks.Select(ParseNetwork)];

        // With both lists empty the middleware accepts the headers from any sender.
        if (settings.TrustAllProxies)
        {
            return options;
        }

        if (proxies.Length == 0 && networks.Length == 0)
        {
            throw Invalid("'Admin:ForwardedHeaders:Enabled' is set without a trusted proxy. Add 'KnownProxies' or 'KnownNetworks', " +
                "or set 'TrustAllProxies' only when the app cannot be reached around the proxy.");
        }

        foreach (IPAddress proxy in proxies)
        {
            options.KnownProxies.Add(proxy);
        }

        foreach (System.Net.IPNetwork network in networks)
        {
            options.KnownIPNetworks.Add(network);
        }

        return options;
    }

    private static IPAddress ParseProxy(string value) =>
        TryParseAddress(value, out IPAddress? address)
            ? address
            : throw Invalid($"'{value}' in 'Admin:ForwardedHeaders:KnownProxies' is not an IP address.");

    private static System.Net.IPNetwork ParseNetwork(string value)
    {
        int slash = value?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        return slash > 0 && TryParseAddress(value![..slash], out _) && System.Net.IPNetwork.TryParse(value.Trim(), out System.Net.IPNetwork network)
            ? network
            : throw Invalid($"'{value}' in 'Admin:ForwardedHeaders:KnownNetworks' is not a network in CIDR notation, such as 10.0.0.0/8.");
    }

    // IPAddress.TryParse also accepts shorthand such as "10" (0.0.0.10), which is surely a mistake here.
    private static bool TryParseAddress(string? value, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IPAddress? address)
    {
        string text = value?.Trim() ?? string.Empty;
        return IPAddress.TryParse(text, out address)
            && (address.AddressFamily == AddressFamily.InterNetworkV6 || text.Count(c => c == '.') == 3);
    }

    private static AdminConfigurationException Invalid(string reason) => new(AdminErrorIds.InvalidForwardedHeaders, reason);
}
