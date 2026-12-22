using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace Preppa.Api.Http;

/// <summary>
/// The visitor's own address, for the limits per address (<see cref="Auth.AddressLimits"/>). Caddy is the way to the API and
/// writes it into <c>X-Forwarded-For</c> (deploy/caddy/Caddyfile); behind the Cloudflare Tunnel Caddy takes it from
/// <c>CF-Connecting-IP</c>. It is personal data: never logged, never stored.
/// </summary>
public static class VisitorAddress
{
    /// <summary>Private networks: Docker's, and the machine itself (<c>dotnet run</c> behind Vite or cloudflared).</summary>
    private static readonly IPNetwork[] ProxyNetworks =
    [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("::1/128"),
        IPNetwork.Parse("fc00::/7"),
    ];

    /// <summary>
    /// <c>UseForwardedHeaders</c> believes <c>X-Forwarded-For</c> only from a peer in a private network, and only its last
    /// value, the one that peer wrote: a visitor cannot choose their own address.
    /// </summary>
    public static IServiceCollection AddVisitorAddress(this IServiceCollection services) =>
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in ProxyNetworks)
            {
                options.KnownIPNetworks.Add(network);
            }
        });

    /// <summary>False: the address is not a visitor's (the proxy did not say whose request it is), or there is none.</summary>
    public static bool IsPublic(HttpContext context) =>
        Of(context) is { } address && !ProxyNetworks.Any(network => network.Contains(address));

    /// <summary>One visitor's key. IPv6: the /64, because one visitor has all of it.</summary>
    public static string KeyOf(HttpContext context)
    {
        if (Of(context) is not { } address)
        {
            return "unknown";
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var network = address.GetAddressBytes();
        Array.Clear(network, 8, 8);
        return $"{new IPAddress(network)}/64";
    }

    private static IPAddress? Of(HttpContext context) =>
        context.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4() : context.Connection.RemoteIpAddress;
}
