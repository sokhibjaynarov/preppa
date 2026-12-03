using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram;

/// <summary>A cook bot whose webhook request passed the secret check.</summary>
public sealed record WebhookBot(long BotId, long CookId);

public static class BotWebhookEndpoints
{
    public const string SecretTokenHeader = "X-Telegram-Bot-Api-Secret-Token";

    internal const string LoggerCategory = "Oshpazim.Api.Telegram.BotWebhook";

    /// <summary>The update handlers <see cref="MapBotWebhookEndpoints"/> dispatches to.</summary>
    public static IServiceCollection AddBotWebhooks(this IServiceCollection services)
    {
        services.AddScoped<PhoneContactHandler>();
        return services;
    }

    /// <summary>
    /// <c>POST /tg/{botId}</c>: anonymous; Telegram proves itself with the bot's own <c>secret_token</c>.
    /// Handled, ignored and unparseable updates all get 200, so Telegram does not redeliver them.
    /// </summary>
    public static IEndpointRouteBuilder MapBotWebhookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/tg/{botId:long}", HandleAsync).AllowAnonymous();
        return endpoints;
    }

    // Logs carry the bot id, user ids, the update kind and why an update was ignored: never the body,
    // the secret, the token, a contact or a phone.
    private static async Task<Results<Ok, UnauthorizedHttpResult>> HandleAsync(
        long botId,
        HttpRequest request,
        OshpazimDbContext db,
        IServiceProvider services,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(LoggerCategory);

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

        if (!HasSecret(request, bot.WebhookSecret))
        {
            logger.LogWarning("Bot webhook for bot {BotId} rejected: missing or wrong secret token.", botId);
            return TypedResults.Unauthorized();
        }

        TelegramUpdate? update;
        try
        {
            update = await JsonSerializer.DeserializeAsync<TelegramUpdate>(
                request.Body, TelegramUpdate.JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            // No exception object in the log: its message can quote the body.
            update = null;
        }

        if (update is null)
        {
            // 200, not 400: Telegram would redeliver an update this code can never parse.
            logger.LogWarning("Bot webhook update for bot {BotId} ignored: malformed update.", botId);
            return TypedResults.Ok();
        }

        await DispatchAsync(new WebhookBot(botId, bot.CookId), update, services, logger, cancellationToken);
        return TypedResults.Ok();
    }

    /// <summary>One branch per update kind the platform handles; every other update is ignored.</summary>
    private static Task DispatchAsync(
        WebhookBot bot,
        TelegramUpdate update,
        IServiceProvider services,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        switch (update)
        {
            case { Message: { Contact: not null } message }:
                return services.GetRequiredService<PhoneContactHandler>().HandleAsync(bot, message, cancellationToken);

            default:
                logger.LogDebug(
                    "Bot webhook update {UpdateId} for bot {BotId} ignored: kind {Kind} is not handled.",
                    update.UpdateId,
                    bot.BotId,
                    update.Message is null ? "other" : "message");
                return Task.CompletedTask;
        }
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
