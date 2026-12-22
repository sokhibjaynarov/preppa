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

/// <summary>
/// The webhook this environment registered at WLCM (<c>settings.wlcm_webhook</c>); the secret only as its SHA-256. Id 0: it
/// was asked for, and WLCM's answer has not come.
/// </summary>
public sealed record WlcmWebhookSetting(long Id, string Url, string SecretHash);

/// <summary>
/// Step 19c: registers <c>{WebhookBaseUrl}/wlcm/webhook</c> at WLCM on start (only in the process that runs the job server,
/// with WLCM on and <c>Wlcm:RegisterWebhook</c>). A partner has at most 3 webhooks, shared with the other environments,
/// and a dev tunnel URL changes on every start, so none of ours may be left behind and nobody else's is touched. Ours are
/// the one stored in <c>settings.wlcm_webhook</c> and any at exactly our URL: WLCM can make a webhook whose answer never
/// comes, and the next start takes that one over. A new URL or secret deletes ours and creates a new one. A failure is a
/// warning: the start goes on, the next start tries again, and <see cref="WlcmReconcileJob"/> writes the payments meanwhile.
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

            // The one whose id never came is known only by the URL it was asked for (a dev tunnel's old one).
            var own = (await webhooks.ListAsync(cancellationToken))
                .Where(webhook => webhook.Id == stored?.Id || webhook.Url.OriginalString == current.Url
                    || (stored is { Id: 0 } && webhook.Url.OriginalString == stored.Url))
                .ToList();

            // WLCM's list need not show a secret, and no call changes one: the stored hash says which secret ours have.
            // Nothing stored: an earlier release made it and stored only answers. It is taken as it is; were its secret
            // another one, only the webhook would fail and the reconcile job would still write the payments.
            var kept = stored is null || stored.SecretHash == current.SecretHash
                ? own.Where(webhook => webhook.Url.OriginalString == current.Url).OrderByDescending(webhook => webhook.Id == stored?.Id).FirstOrDefault()
                : null;
            foreach (var webhook in own.Where(webhook => webhook.Id != kept?.Id))
            {
                await DeleteAsync(webhooks, webhook.Id, cancellationToken);
            }

            if (kept is null)
            {
                // Before the call: when its answer is lost, the next start knows what the webhook it finds was made with.
                await StoreAsync(current);
                var created = await webhooks.CreateAsync(new Uri(current.Url), online.Options.WebhookSecret, cancellationToken);
                await StoreAsync(current with { Id = created.Id });
                LogRegistered(logger, created.Id);
            }
            else if (kept.Id != stored?.Id)
            {
                await StoreAsync(current with { Id = kept.Id });
                LogTakenOver(logger, kept.Id);
            }

            async Task StoreAsync(WlcmWebhookSetting setting)
            {
                var value = JsonSerializer.Serialize(setting);
                if (row is null)
                {
                    row = new Setting { Key = SettingKey, Value = value, CreatedAt = time.GetUtcNow() };
                    db.Settings.Add(row);
                }
                else
                {
                    row.Value = value;
                }

                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never the secret or the exception message: the type, and for a WLCM answer its call and code.
            var wlcm = exception as WlcmApiException;
            LogFailed(logger, exception.GetType().Name, wlcm?.Method, wlcm?.Path, (int?)wlcm?.StatusCode, wlcm?.ErrorCode);
        }
    }

    /// <summary>Deletes a webhook of ours; one already gone (404) is fine.</summary>
    private async Task DeleteAsync(Wlcm.Webhooks.IWlcmWebhooks webhooks, long id, CancellationToken cancellationToken)
    {
        try
        {
            await webhooks.DeleteAsync(id, cancellationToken);
            LogDeleted(logger, id);
        }
        catch (WlcmApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook {WebhookId} registered.")]
    private static partial void LogRegistered(ILogger logger, long webhookId);

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook {WebhookId} was already at our URL: taken over.")]
    private static partial void LogTakenOver(ILogger logger, long webhookId);

    [LoggerMessage(Level = LogLevel.Information, Message = "WLCM webhook {WebhookId} of an earlier start deleted.")]
    private static partial void LogDeleted(ILogger logger, long webhookId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "WLCM webhook not registered ({ErrorType}, {Method} {Path}, HTTP {StatusCode} {ErrorCode}); the next start tries again.")]
    private static partial void LogFailed(ILogger logger, string errorType, string? method, string? path, int? statusCode, string? errorCode);
}
