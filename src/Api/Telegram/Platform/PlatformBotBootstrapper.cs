using Microsoft.Extensions.Options;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// On startup, when <c>Telegram:WebhookBaseUrl</c> is set: turns on bot management for the platform bot if it is
/// off (<c>setMySettings(can_manage_bots)</c>, Bot API 10.5), registers its webhook with its own
/// <c>secret_token</c> and its commands. Failures are logged and in <c>bot_errors</c>; the API still starts.
/// </summary>
public sealed class PlatformBotBootstrapper(
    IServiceScopeFactory scopes,
    BotGateway gateway,
    PlatformBot platform,
    MiniAppLinks links,
    ILogger<PlatformBotBootstrapper> logger) : BackgroundService
{
    /// <summary>Updates the platform bot receives.</summary>
    public static readonly UpdateType[] PlatformUpdates = [UpdateType.Message, UpdateType.CallbackQuery, UpdateType.ManagedBot];

    /// <summary>Points the platform bot's webhook at this API; also when the 5-minute check finds it elsewhere.</summary>
    /// <exception cref="BotCallFailedException">Telegram refused the call, or no answer came back.</exception>
    public static Task SetWebhookAsync(BotGateway gateway, PlatformBot platform, string url, CancellationToken cancellationToken) =>
        gateway.CallAsync(
            platform.Target,
            null,
            "setWebhook",
            (client, ct) => client.SetWebhook(url, allowedUpdates: PlatformUpdates, secretToken: platform.WebhookSecret, cancellationToken: ct),
            cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (links.WebhookFor(platform.Id) is not { } webhookUrl)
        {
            logger.LogInformation("Telegram:WebhookBaseUrl is empty: the platform bot webhook is not registered.");
            return;
        }

        try
        {
            var me = await gateway.CallAsync(platform.Target, null, "getMe", (client, ct) => client.GetMe(ct), stoppingToken);
            platform.Remember(me.Username);
            if (!me.CanManageBots)
            {
                await gateway.CallAsync(
                    platform.Target,
                    null,
                    "setMySettings",
                    (client, ct) => client.SetMySettings(canManageBots: true, cancellationToken: ct),
                    stoppingToken);
                logger.LogInformation("Platform bot: bot management turned on.");
            }

            await SetWebhookAsync(gateway, platform, webhookUrl, stoppingToken);

            await using var scope = scopes.CreateAsyncScope();
            var texts = scope.ServiceProvider.GetRequiredService<BotTexts>();
            foreach (var (language, code) in new[] { (Language.Uz, (string?)null), (Language.Ru, "ru") })
            {
                BotCommand[] commands =
                [
                    new("start", await texts.GetAsync("cmd.start", language, null, stoppingToken)),
                    new("today", await texts.GetAsync("cmd.today", language, null, stoppingToken)),
                    new("summary", await texts.GetAsync("cmd.summary", language, null, stoppingToken)),
                    new("language", await texts.GetAsync("cmd.language", language, null, stoppingToken)),
                    new("help", await texts.GetAsync("cmd.help", language, null, stoppingToken)),
                ];
                await gateway.CallAsync(
                    platform.Target,
                    null,
                    "setMyCommands",
                    (client, ct) => client.SetMyCommands(commands, languageCode: code, cancellationToken: ct),
                    stoppingToken);
            }

            logger.LogInformation("Platform bot {BotId}: webhook and commands registered.", platform.Id);
        }
        catch (BotCallFailedException exception)
        {
            logger.LogError(
                "Platform bot setup failed: {Method} returned {ErrorCode}.", exception.Method, exception.ErrorCode);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
