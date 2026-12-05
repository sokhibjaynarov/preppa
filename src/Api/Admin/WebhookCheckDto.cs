using Oshpazim.Domain.Platform;

namespace Oshpazim.Api.Admin;

/// <summary>
/// The latest webhook health check of one bot (<c>webhook_checks</c>, written every 5 minutes by
/// <c>WebhookHealthCheckJob</c>). <paramref name="CheckError"/> is set when <c>getWebhookInfo</c> itself failed.
/// </summary>
public sealed record WebhookCheckDto(
    long BotId,
    DateTimeOffset CheckedAt,
    int PendingUpdateCount,
    DateTimeOffset? LastErrorAt,
    string? LastErrorMessage,
    bool UrlMatches,
    string? CheckError)
{
    public static WebhookCheckDto From(WebhookCheck check) => new(
        check.BotId,
        check.CheckedAt,
        check.PendingUpdateCount,
        check.LastErrorAt,
        check.LastErrorMessage,
        check.UrlMatches,
        check.CheckError);
}
