using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Preppa.Api.Auth;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence.Conventions;

namespace Preppa.Api.Cooks;

/// <summary>
/// Photo uploads of the cook panel (dish photo, cook photo): multipart field <c>file</c>, converted by
/// <see cref="ImageUploads"/> (800 px WebP, no metadata) and stored in R2; the database keeps only the key.
/// </summary>
internal static class CookPhotos
{
    /// <summary>Request limit: the 10 MB image plus multipart overhead. Larger requests are cut off by the server.</summary>
    public const long MaxRequestBytes = ImageProcessor.MaxBytes + (1024 * 1024);

    /// <summary>A route with a limit of its own (receipts) sets it after this call: the last policy is the one in force.</summary>
    public static RouteHandlerBuilder AsPhotoUpload(this RouteHandlerBuilder endpoint) => endpoint
        .DisableAntiforgery() // bearer-token API, no cookies: nothing for a cross-site form to ride on
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
        .RequireRateLimiting(RateLimits.ImageUploads);

    /// <summary>Uploads <paramref name="file"/> into <paramref name="folder"/>: the new key, or the problem to answer.</summary>
    public static async Task<(string? Key, ProblemHttpResult? Problem)> UploadAsync(
        IFormFile? file, string folder, ImageUploads uploads, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return (null, Problem(StatusCodes.Status400BadRequest, "file_required", "Send the photo as multipart field 'file'."));
        }

        try
        {
            await using var content = file.OpenReadStream();
            return (await uploads.UploadAsync(content, folder, cancellationToken), null);
        }
        catch (ImageRejectedException rejected)
        {
            return (null, Problem(StatusCodes.Status400BadRequest, SnakeCaseEnum.ToSnakeCase(rejected.Reason.ToString()), "The photo was rejected."));
        }
        catch (ImageStoreUnavailableException)
        {
            return (null, Unavailable());
        }
    }

    public static ProblemHttpResult Unavailable() =>
        Problem(StatusCodes.Status503ServiceUnavailable, "images_unavailable", "Photo storage is not available.");

    /// <summary>Deletes a replaced photo after the database no longer points at it; a failure only leaves an orphan.</summary>
    public static async Task DeleteQuietlyAsync(IImageStore store, string? key, ILogger logger)
    {
        if (key is null)
        {
            return;
        }

        try
        {
            await store.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "Could not delete replaced image {Key}", key);
        }
    }

    public static ProblemHttpResult Problem(int status, string code, string title) =>
        TypedResults.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
