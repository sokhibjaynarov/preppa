namespace Oshpazim.Api;

/// <summary>SPEC "Boshqa qoidalar": CORS is open only to the platform's own origins (Mini App, admin panel).</summary>
public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    /// <summary>Origins such as <c>https://app.example.uz</c>: scheme and host, no path or trailing slash.</summary>
    public string?[] AllowedOrigins { get; set; } = [];

    /// <summary>The configured origins without blank entries (docker-compose passes an unset origin as "").</summary>
    public string[] GetOrigins() =>
        AllowedOrigins.OfType<string>().Select(origin => origin.Trim()).Where(origin => origin.Length > 0).ToArray();
}
