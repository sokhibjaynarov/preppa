using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Preppa.Api.Http;

namespace Preppa.Api.Auth;

/// <summary>Requests a minute from one visitor address to the anonymous endpoints (section <c>AddressLimits</c>).</summary>
public sealed class AddressLimitOptions
{
    public const string SectionName = "AddressLimits";

    /// <summary>Generous: at lunch time a whole building can share one mobile address.</summary>
    public int MiniAppSignIn { get; set; } = 1200;

    /// <summary>Strict: a handful of people sign in here, about once a day.</summary>
    public int AdminSignIn { get; set; } = 10;

    /// <summary>An admin's one-time code for a cook's Mini App.</summary>
    public int ImpersonationExchange { get; set; } = 30;

    /// <summary>All courier routes together; each link has its own, smaller limit (<see cref="RateLimits.Courier"/>).</summary>
    public int Courier { get; set; } = 600;

    /// <summary>All pay links together; each invoice has its own, smaller limit (<see cref="RateLimits.InvoicePay"/>).</summary>
    public int InvoicePay { get; set; } = 60;

    /// <summary>Everybody who opens a map asks for it once in 5 minutes.</summary>
    public int MapsConfig { get; set; } = 1200;

    /// <summary>
    /// Errors of the apps, at most 5 from one page load. All addresses together have a limit of their own
    /// (<see cref="Api.ClientErrors.ClientErrorBudget"/>).
    /// </summary>
    public int ClientErrors { get; set; } = 30;

    /// <summary>What browsers report about a site's Content-Security-Policy; the same common limit.</summary>
    public int CspReports { get; set; } = 30;

    /// <summary>All reads of the cooks' public sites together; many phones of one mobile operator share an address.</summary>
    public int Store { get; set; } = 600;

    /// <summary>Saved carts of the sites: each change of one, brought together for half a second.</summary>
    public int StoreCarts { get; set; } = 60;

    /// <summary>What the sites count: a visit, a cart taken to Telegram.</summary>
    public int StoreEvents { get; set; } = 60;

    public bool AreValid =>
        MiniAppSignIn > 0 && AdminSignIn > 0 && ImpersonationExchange > 0 && Courier > 0 && InvoicePay > 0 && MapsConfig > 0
        && ClientErrors > 0 && CspReports > 0 && Store > 0 && StoreCarts > 0 && StoreEvents > 0;
}

/// <summary>Endpoint metadata: the limit per visitor address of an anonymous endpoint. Endpoints with the same one share it.</summary>
public sealed class AddressLimit
{
    public static readonly AddressLimit MiniAppSignIn = new("miniapp-sign-in", options => options.MiniAppSignIn);
    public static readonly AddressLimit AdminSignIn = new("admin-sign-in", options => options.AdminSignIn);
    public static readonly AddressLimit ImpersonationExchange = new("impersonation-exchange", options => options.ImpersonationExchange);
    public static readonly AddressLimit Courier = new("courier", options => options.Courier);
    public static readonly AddressLimit InvoicePay = new("invoice-pay", options => options.InvoicePay);
    public static readonly AddressLimit MapsConfig = new("maps-config", options => options.MapsConfig);
    public static readonly AddressLimit ClientErrors = new("client-errors", options => options.ClientErrors);
    public static readonly AddressLimit CspReports = new("csp-reports", options => options.CspReports);

    public static readonly AddressLimit Store = new("store", options => options.Store);
    public static readonly AddressLimit StoreCarts = new("store-carts", options => options.StoreCarts);
    public static readonly AddressLimit StoreEvents = new("store-events", options => options.StoreEvents);

    private AddressLimit(string name, Func<AddressLimitOptions, int> permitsPerMinute)
    {
        Name = name;
        PermitsPerMinute = permitsPerMinute;
    }

    public string Name { get; }

    public Func<AddressLimitOptions, int> PermitsPerMinute { get; }

    public override string ToString() => Name;
}

/// <summary>
/// The rate limiter's first check (SPEC "Boshqa qoidalar"): an endpoint marked with an <see cref="AddressLimit"/> takes so many
/// requests a minute from one visitor address. It comes before the endpoint's own policy (<see cref="RateLimits"/>), so a
/// courier or pay route has both. In memory, like those.
/// </summary>
public sealed class AddressLimits(IOptions<AddressLimitOptions> options, ILogger<AddressLimits> logger)
{
    private int _warned;

    public RateLimitPartition<string> PartitionOf(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<AddressLimit>() is not { } limit)
        {
            return RateLimitPartition.GetNoLimiter("");
        }

        if (!VisitorAddress.IsPublic(context) && Interlocked.Exchange(ref _warned, 1) == 0)
        {
            // Normal on a developer's machine. On a server it means Caddy does not pass the visitor's address on.
            logger.LogWarning("A request came without a public visitor address: such requests share one limit. Behind a proxy, check X-Forwarded-For.");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            $"{limit.Name} {VisitorAddress.KeyOf(context)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit.PermitsPerMinute(options.Value),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
    }
}

public static class AddressLimitExtensions
{
    /// <summary>Every anonymous endpoint needs one, or a reason in <c>AnonymousEndpointTests</c> to have none.</summary>
    public static TBuilder LimitByAddress<TBuilder>(this TBuilder endpoint, AddressLimit limit)
        where TBuilder : IEndpointConventionBuilder =>
        endpoint.WithMetadata(limit);
}
