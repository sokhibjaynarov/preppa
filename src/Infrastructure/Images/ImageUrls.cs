using Microsoft.Extensions.Options;

namespace Oshpazim.Infrastructure.Images;

/// <summary>Public URL of a stored image: the database keeps only the object key.</summary>
public sealed class ImageUrls(IOptions<R2Options> options)
{
    private readonly string _baseUrl = options.Value.PublicBaseUrl.TrimEnd('/');

    /// <summary>Null for no key, or when images are not configured.</summary>
    public string? For(string? key) =>
        string.IsNullOrEmpty(key) || _baseUrl.Length == 0 ? null : $"{_baseUrl}/{key}";
}
