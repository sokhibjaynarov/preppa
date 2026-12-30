using System.Text.RegularExpressions;

namespace Preppa.Api.Store;

/// <summary>The cooks' public sites (21-qadam), section <c>Store</c>.</summary>
public sealed partial class StoreOptions
{
    public const string SectionName = "Store";

    public const string InvalidHostSuffixMessage = "Store:HostSuffix must be empty or what follows a site's name in its host, like .preppa.uz.";

    /// <summary>
    /// What follows a site's name in its host: <c>.preppa.uz</c>, on the test server <c>-preppa.example.uz</c> (its
    /// certificate covers one level of names). Empty: this server has no sites.
    /// </summary>
    public string HostSuffix { get; set; } = string.Empty;

    /// <summary>How long an answer is given again without asking the database: a story brings hundreds of people at once.</summary>
    public TimeSpan CacheFor { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Saved carts a minute for one site, all visitors together: every change of a cart is saved.</summary>
    public int CartsPerMinute { get; set; } = 600;

    public bool HasValidHostSuffix => HostSuffix.Length == 0 || Suffix().IsMatch(HostSuffix);

    public string? UrlOf(string slug) => HostSuffix.Length == 0 ? null : $"https://{slug}{HostSuffix}";

    [GeneratedRegex(@"\A[.-][a-z0-9-]+(\.[a-z0-9-]+)+\z")]
    private static partial Regex Suffix();
}
