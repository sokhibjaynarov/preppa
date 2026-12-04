namespace Oshpazim.Infrastructure.Images;

/// <summary>
/// Cloudflare R2 bucket for dish and cook photos (S3 API). All empty: images are not configured
/// (tests, CI, a developer without the dev bucket) and uploads answer 503. Otherwise every value is required.
/// </summary>
public sealed class R2Options
{
    public const string SectionName = "R2";

    /// <summary>Cloudflare account id; the S3 endpoint is <c>https://{AccountId}.r2.cloudflarestorage.com</c>.</summary>
    public string AccountId { get; set; } = "";

    public string AccessKeyId { get; set; } = "";

    /// <summary>A secret: never log it.</summary>
    public string SecretAccessKey { get; set; } = "";

    public string Bucket { get; set; } = "";

    /// <summary>Public HTTPS origin of the bucket (custom domain); the Mini App loads images from it.</summary>
    public string PublicBaseUrl { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AccountId) || !string.IsNullOrWhiteSpace(AccessKeyId)
        || !string.IsNullOrWhiteSpace(SecretAccessKey) || !string.IsNullOrWhiteSpace(Bucket)
        || !string.IsNullOrWhiteSpace(PublicBaseUrl);

    internal bool IsComplete => !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(AccessKeyId)
        && !string.IsNullOrWhiteSpace(SecretAccessKey) && !string.IsNullOrWhiteSpace(Bucket)
        && !string.IsNullOrWhiteSpace(PublicBaseUrl);

    internal static bool IsPlainHttpsUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && !value.Contains('?', StringComparison.Ordinal)
        && !value.Contains('#', StringComparison.Ordinal);
}
