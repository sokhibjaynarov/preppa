using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Provisioning;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

/// <param name="Language">Which language the descriptions are for (uz or ru, the only ones the bot profile sets); Uzbek when
/// not given.</param>
public sealed record BotProfileRequest(string? Name, string? Description, string? ShortDescription, Language? Language);

public static class CookBotProfileEndpoints
{
    /// <summary>
    /// <c>PATCH /api/cook/bot-profile</c> (SPEC "Oshpaz botini yaratish" step 6, "Oshpaz paneli" 10): the bot's name,
    /// description and short description. Lengths are checked here against Telegram's limits
    /// (<see cref="BotProfileLimits"/>), so applying them to the bot never fails on length. The matching set-up steps
    /// are reopened and the set-up job applies them. A tenant endpoint: the cook's own rows only.
    /// </summary>
    public static IEndpointRouteBuilder MapCookBotProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/cook").RequireCookTenant().MapPatch("bot-profile", UpdateAsync);
        return endpoints;
    }

    private static async Task<Results<NoContent, ValidationProblem>> UpdateAsync(
        BotProfileRequest request,
        ClaimsPrincipal user,
        PreppaDbContext db,
        BotSetup setup,
        ProvisioningSignal provisioning,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim();
        var errors = new Dictionary<string, string[]>();
        if (name is not null && name.Length is 0 or > BotProfileLimits.Name)
        {
            errors["name"] = [$"1–{BotProfileLimits.Name} characters."];
        }

        if (request.Description is { Length: > BotProfileLimits.Description })
        {
            errors["description"] = [$"At most {BotProfileLimits.Description} characters."];
        }

        if (request.ShortDescription is { Length: > BotProfileLimits.ShortDescription })
        {
            errors["shortDescription"] = [$"At most {BotProfileLimits.ShortDescription} characters."];
        }

        // Telegram shows a bot's profile by the app's language and the bots set only the default (Uzbek) and ru
        // (owner, 2026-12-08): an English profile text would never be seen.
        if (request.Language is { } requested && requested is not (Language.Uz or Language.Ru))
        {
            errors["language"] = ["Only uz or ru."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var cookId = user.GetCookId();
        var language = request.Language ?? Language.Uz;
        var steps = new List<BotSetupStepKind>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var bot = await db.CookBots.FirstOrDefaultAsync(cancellationToken);
        if (bot is not null)
        {
            await setup.LockAsync(bot.BotId, cancellationToken);
        }

        if (name is not null)
        {
            var cook = await db.Cooks.SingleAsync(candidate => candidate.Id == cookId, cancellationToken);
            cook.DisplayName = name;

            // The shared descriptions name the cook.
            steps.AddRange([BotSetupStepKind.Name, BotSetupStepKind.Description, BotSetupStepKind.ShortDescription]);
        }

        if (request.Description is { } description)
        {
            await SetTextAsync(db, cookId, "bot.description", language, description, time, cancellationToken);
            steps.Add(BotSetupStepKind.Description);
        }

        if (request.ShortDescription is { } shortDescription)
        {
            await SetTextAsync(db, cookId, "bot.short_description", language, shortDescription, time, cancellationToken);
            steps.Add(BotSetupStepKind.ShortDescription);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (bot is not null && steps.Count > 0)
        {
            await setup.OpenAsync(bot, steps.Distinct(), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        provisioning.Notify();
        return TypedResults.NoContent();
    }

    /// <summary>
    /// The cook's own text for <paramref name="key"/>, which <see cref="BotTexts"/> prefers to the shared one. One atomic
    /// statement: a cook without a bot has no bot lock, and two first saves at once are one row (raw SQL carries cook_id).
    /// </summary>
    private static Task SetTextAsync(
        PreppaDbContext db, long cookId, string key, Language language, string text, TimeProvider time, CancellationToken cancellationToken)
    {
        var code = language switch { Language.Ru => "ru", Language.En => "en", _ => "uz" };
        return db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO message_templates (key, lang, text, cook_id, created_at)
            VALUES ({key}, {code}, {text}, {cookId}, {time.GetUtcNow()})
            ON CONFLICT (key, lang, cook_id) DO UPDATE SET text = EXCLUDED.text
            """,
            cancellationToken);
    }
}
