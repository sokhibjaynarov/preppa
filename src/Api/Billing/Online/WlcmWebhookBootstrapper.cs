using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Api.Deadlines;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Wlcm;

namespace Preppa.Api.Billing.Online;

/// <summary>The webhook this environment registered at WLCM (<c>settings.wlcm_webhook</c>); the secret only as its SHA-256.</summary>
public sealed record WlcmWebhookSetting(long Id, string Url, string SecretHash);

/// <summary>
/// Step 19c: registers <c>{WebhookBaseUrl}/wlcm/webhook</c> at WLCM on start (only in the process that runs the job server,
/// with WLCM on and <c>Wlcm:RegisterWebhook</c>). A partner has at most 3 webhooks, shared with the other environments,
/// and a dev tunnel URL changes on every start: a new URL or secret deletes only the webhook stored in
/// <c>settings.wlcm_webhook</c> and creates the new one. A failure is a warning: the start goes on, the next start tries
/// again, and <see cref="WlcmReconcileJob"/> writes the payments meanwhile.
/// </summary>
public sealed partial class WlcmWebhookBootstrapper(
    IServiceScopeFactory scopes,
    OnlineBilling online,
    IOptions<JobsOptions> jobs,
    TimeProvider time,
    ILogger<WlcmWebhookBootstrapper> logger) : BackgroundService
{
    public const string SettingKey = "wlcm_webhook";

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        online.IsEnabled && online.Options.RegisterWebhook && jobs.Value.RunServer
            ? EnsureAsync(stoppingToken)
            : Task.CompletedTask;

    /// <summary>Makes sure WLCM has this environment's webhook with the current secret. Never throws but on cancellation.</summary>
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (!online.IsEnabled)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            var webhooks = scope.ServiceProvider.GetRequiredService<IWlcmClient>().Webhooks;
            var current = new WlcmWebhookSetting(0, online.WebhookUrl, Hash(online.Options.WebhookSecret));

            var row = await db.Settings.SingleOrDefaultAsync(setting => setting.Key == SettingKey, cancellationToken);
            var stored = row is null ? null : JsonSerializer.Deserialize<WlcmWebhookSetting>(row.Value);
            if (stored is not null)
            {
                if (stored with { Id = 0 } == current)
                {
                    var registered = await webhooks.ListAsync(cancellationToken);
                    if (registered.Any(webhook => webhook.Id == stored.Id && webhook.Url.OriginalString == current.Url))
                    {
                        return;
                    }
                }

                await DeleteAsync(webhooks, stored.Id, cancellationToken);
            }

            var created = await webhooks.CreateAsync(new Uri(current.Url), online.Options.WebhookSecret, cancellationToken);
            var value = JsonSerializer.Serialize(current with { Id = created.Id });
            if (row is null)
            {
                db.Settings.Add(new Setting { Key = SettingKey, Value = value, CreatedAt = time.GetUtcNow() });
            }
            else
            {
                row.Value = value;
            }

            await db.SaveChangesAsync(cancellationToken);
            LogRegistered(logger, created.Id);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never the secret or the exception message: the type, and for a WLCM answer its call and code.
            var wlcm = exception as WlcmApiException;
            LogFailed(logger, exception.GetType().Name, wlcm?.Method, wlcm?.Path, (int?)wlcm?.StatusCode, wlcm?.ErrorCode);
        }
    }

    /// <summary>Deletes the stored webhook; one already gone (404) is fine.</summary>
    private static async Task DeleteAsync(Wlcm.Webhooks.IWlcmWebhooks webhooks, long id, CancellationToken cancellationToken)
    {
        try
        {
            await webhooks.DeleteAsync(id, cancellationToken);
        }
        catch (WlcmApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook {WebhookId} registered.")]
    private static partial void LogRegistered(ILogger logger, long webhookId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "WLCM webhook not registered ({ErrorType}, {Method} {Path}, HTTP {StatusCode} {ErrorCode}); the next start tries again.")]
    private static partial void LogFailed(ILogger logger, string errorType, string? method, string? path, int? statusCode, string? errorCode);
}
