using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Telegram.CookBots;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Telegram.Platform;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace Preppa.Api.Telegram;

/// <summary>A cook bot whose webhook request passed the secret check.</summary>
public sealed record WebhookBot(long BotId, long CookId)
{
    public BotTarget Target => new(BotId, CookId);
}

public static class BotWebhookEndpoints
{
    public const string SecretTokenHeader = "X-Telegram-Bot-Api-Secret-Token";

    internal const string LoggerCategory = "Preppa.Api.Telegram.BotWebhook";

    /// <summary>Update handlers, bot texts and the background services of the bots.</summary>
    public static IServiceCollection AddBotWebhooks(this IServiceCollection services)
    {
        services.AddScoped<ReceivedUpdates>();
        services.AddScoped<BotTexts>();
        services.AddScoped<AfterCommit>();
        services.AddScoped<FollowUpCalls>();
        services.AddScoped<BotOutbox>();
        services.AddScoped<OutboxOutcomes>();
        services.AddSingleton<MiniAppLinks>();
        services.AddSingleton<GroupRefs>();

        services.AddScoped<PhoneContactHandler>();
        services.AddScoped<LocationMessageHandler>();
        services.AddScoped<CookBotUpdateHandler>();
        services.AddScoped<GroupMembershipHandler>();
        services.AddScoped<PlatformUpdateHandler>();
        services.AddScoped<PlatformWelcome>();
        services.AddScoped<PhoneQuestion>();
        services.AddScoped<RegistrationReplies>();
        services.AddScoped<HandoverReplies>();
        services.AddScoped<CookReplies>();
        services.AddScoped<OwnerCommands>();
        services.AddScoped<CookRegistration>();
        services.AddScoped<BotCreationRequests>();
        services.AddScoped<CreateBotButton>();
        services.AddScoped<OpenCookButton>();
        services.AddScoped<GroupLinks>();
        services.AddScoped<SupportContact>();
        services.AddScoped<BotTokenRefresher>();
        services.AddScoped<ManagedBotHandler>();
        services.AddScoped<BotProvisioner>();
        services.AddScoped<BotSetup>();
        services.AddSingleton<RevokedBots>();
        services.AddScoped<BotLinksReconciler>();
        services.AddScoped<PlatformAlerts>();
        services.AddScoped<CookMessenger>();
        services.AddScoped<BotLanguage>();

        services.AddSingleton<ProvisioningSignal>();
        services.AddSingleton<OutboxSignal>();
        services.AddSingleton<MenuPosts.MenuPostSignal>();
        services.AddSingleton<MenuPosts.MenuPostUpdateSignal>();
        services.AddHostedService<OutboxSender>();
        services.AddHostedService<BotProvisioningWorker>();
        services.AddHostedService<PlatformBotBootstrapper>();
        services.AddHostedService<ReceivedUpdateRetention>();

        // Group menu posts (SPEC "Menyu posti").
        services.AddOptions<MenuPosts.MenuPostOptions>().BindConfiguration(MenuPosts.MenuPostOptions.SectionName);
        services.AddScoped<MenuPosts.MenuPostRenderer>();
        services.AddScoped<MenuPosts.MenuPostSender>();
        services.AddSingleton<MenuPosts.ISlowCycleAlert, MenuPosts.SentrySlowCycleAlert>();
        services.AddHostedService<MenuPosts.MenuPostPublisher>();
        services.AddHostedService<MenuPosts.MenuPostUpdater>();
        return services;
    }

    /// <summary>
    /// <c>POST /tg/{botId}</c> for the platform bot and every cook bot: anonymous; Telegram proves itself with the
    /// bot's own <c>secret_token</c>. Handled, ignored, duplicate and unparseable updates get 200, so Telegram does
    /// not redeliver them; a handler failure gets 500, so it does. The update's claim, the handler's changes and the
    /// Bot API calls it queues (<see cref="BotOutbox"/>) commit in one transaction: a failure or a crash mid-handler
    /// leaves nothing behind, and the redelivery runs the handler again. Telegram is never called inside that
    /// transaction (it may take a minute to answer, and the connection pool is small): what a handler must know is asked
    /// before it (<see cref="PlatformUpdateHandler.PrepareAsync"/>), the rest after it (<see cref="FollowUpCalls"/>).
    /// </summary>
    public static IEndpointRouteBuilder MapBotWebhookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/tg/{botId:long}", HandleAsync).AllowAnonymous();
        return endpoints;
    }

    // Logs carry the bot id, user ids, the update id and kind and why an update was ignored: never the body,
    // the secret, the token, a contact or a phone.
    private static async Task<Results<Ok, UnauthorizedHttpResult>> HandleAsync(
        long botId,
        HttpRequest request,
        PreppaDbContext db,
        PlatformBot platformBot,
        ReceivedUpdates receivedUpdates,
        AfterCommit afterCommit,
        FollowUpCalls followUps,
        IServiceProvider services,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(LoggerCategory);

        string expectedSecret;
        WebhookBot? cookBot = null;
        if (botId == platformBot.Id)
        {
            expectedSecret = platformBot.WebhookSecret;
        }
        else
        {
            // Platform code with no tenant: the bot id alone names the cook.
            var bot = await db.CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .AsNoTracking()
                .Where(candidate => candidate.BotId == botId)
                .Select(candidate => new { candidate.CookId, candidate.WebhookSecret, candidate.Status })
                .SingleOrDefaultAsync(cancellationToken);
            if (bot is null || bot.Status != CookBotStatus.Active)
            {
                logger.LogInformation("Bot webhook for bot {BotId} rejected: unknown or inactive bot.", botId);
                return TypedResults.Unauthorized();
            }

            expectedSecret = bot.WebhookSecret;
            cookBot = new WebhookBot(botId, bot.CookId);
        }

        if (!HasSecret(request, expectedSecret))
        {
            logger.LogWarning("Bot webhook for bot {BotId} rejected: missing or wrong secret token.", botId);
            return TypedResults.Unauthorized();
        }

        Update? update;
        try
        {
            update = await JsonSerializer.DeserializeAsync<Update>(request.Body, JsonBotAPI.Options, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            // No exception object in the log: its message can quote the body.
            update = null;
        }

        if (update is null || update.Id <= 0)
        {
            // 200, not 400: Telegram would redeliver an update this code can never parse.
            logger.LogWarning("Bot webhook update for bot {BotId} ignored: malformed update.", botId);
            return TypedResults.Ok();
        }

        var kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(update.Type.ToString());
        try
        {
            var platformUpdates = cookBot is null ? services.GetRequiredService<PlatformUpdateHandler>() : null;
            var prepared = platformUpdates is null ? null : await platformUpdates.PrepareAsync(update, cancellationToken);

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // A concurrent delivery of the same update waits here until this transaction ends.
            if (!await receivedUpdates.TryClaimAsync(botId, update.Id, kind, cancellationToken))
            {
                logger.LogInformation(
                    "Bot webhook update {UpdateId} for bot {BotId} ignored: already received.", update.Id, botId);
                return TypedResults.Ok();
            }

            if (platformUpdates is not null)
            {
                await platformUpdates.HandleAsync(update, prepared, cancellationToken);
            }
            else
            {
                await services.GetRequiredService<CookBotUpdateHandler>().HandleAsync(cookBot!, update, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // Rolled back with the claim: Telegram redelivers on 500 and the handler runs again.
            logger.LogError(
                "Bot webhook update {UpdateId} ({Kind}) for bot {BotId} failed: {ExceptionType}.",
                update.Id,
                kind,
                botId,
                exception.GetType().Name);
            throw;
        }

        afterCommit.Run();
        await followUps.RunAsync(cancellationToken);
        return TypedResults.Ok();
    }

    /// <summary>Exactly one non-empty header value, equal to the bot's secret, compared in constant time.</summary>
    private static bool HasSecret(HttpRequest request, string expected)
    {
        var provided = request.Headers[SecretTokenHeader];
        return provided.Count == 1
            && provided[0] is { Length: > 0 } value
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(value), Encoding.UTF8.GetBytes(expected));
    }
}
