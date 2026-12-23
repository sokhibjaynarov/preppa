using Microsoft.Extensions.Options;
using Preppa.Api.Auth;

namespace Preppa.Api.Maps;

/// <summary>Map settings (SPEC "Joylashuv va xarita"): the vector style the Mini App's map loads.</summary>
public sealed class MapsOptions
{
    public const string SectionName = "Maps";

    public const string InvalidStyleUrlMessage = "Maps:StyleUrl must be an https URL.";

    /// <summary>MapLibre style JSON. Default (appsettings.json): OpenFreeMap "liberty"; self-hosting is step 15.</summary>
    public string StyleUrl { get; set; } = string.Empty;

    public bool HasValidStyleUrl =>
        Uri.TryCreate(StyleUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}

public sealed record MapsConfigResponse(string StyleUrl);

public static class MapsEndpoints
{
    public static IServiceCollection AddMaps(this IServiceCollection services)
    {
        services.AddOptions<MapsOptions>()
            .BindConfiguration(MapsOptions.SectionName)
            .Validate(options => options.HasValidStyleUrl, MapsOptions.InvalidStyleUrlMessage)
            .ValidateOnStart();
        return services;
    }

    /// <summary>Anonymous (plan decision 8): not a secret, and the courier page (step 13) has no session.</summary>
    public static IEndpointRouteBuilder MapMapsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/maps/config", (HttpContext context, IOptions<MapsOptions> options) =>
        {
            context.Response.Headers.CacheControl = "public, max-age=300";
            return TypedResults.Ok(new MapsConfigResponse(options.Value.StyleUrl));
        }).AllowAnonymous().LimitByAddress(AddressLimit.MapsConfig);
        return endpoints;
    }
}
