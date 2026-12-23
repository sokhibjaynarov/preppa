using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

public sealed record MessageTemplateDto(string Key, Language Lang, string Text, string? DefaultText, bool IsDefault)
{
    public static MessageTemplateDto Of(string key, Language lang, string text)
    {
        var standard = DefaultTemplates.TryGet(key, lang, out var found) ? found : null;
        return new MessageTemplateDto(key, lang, text, standard, standard is not null && standard == text);
    }
}

public sealed record MessageTemplateList(IReadOnlyList<MessageTemplateDto> Items);

public sealed record MessageTemplateRequest(string? Key, string? Lang, string? Text);

/// <summary>
/// "Xabar matnlari" on the Settings page (owner only): the shared texts (<c>cook_id IS NULL</c>), one edited at a time.
/// A cook's own text is never listed or touched. An edit keeps the <c>{name}</c> tokens the code fills in, stays inside the
/// bot profile limits for the keys that become one, and may not say "ofis" (SPEC "Manzillar va xarita"). The texts are read
/// from the table on every use, so an edit applies at once.
/// </summary>
public static class MessageTemplateEndpoints
{
    public const int MaxTextLength = 4096;

    private static readonly string[] Filters = [TenantFilter.Name];

    private static readonly string[] ForbiddenWords = ["ofis", "офис", "office"];

    public static IEndpointRouteBuilder MapMessageTemplateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/templates").RequireAuthorization(Policies.Owner);
        group.MapGet("", ListAsync);
        group.MapPut("", UpdateAsync);
        group.MapPost("reset", ResetAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<MessageTemplateList>, ValidationProblem>> ListAsync(
        string? prefix, string? lang, PreppaDbContext db, CancellationToken cancellationToken)
    {
        Language? language = null;
        if (!string.IsNullOrEmpty(lang))
        {
            if (!TryParseLanguage(lang, out var parsed))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["lang"] = ["uz, ru or en."] });
            }

            language = parsed;
        }

        var query = db.MessageTemplates.IgnoreQueryFilters(Filters).AsNoTracking().Where(template => template.CookId == null);
        if (!string.IsNullOrEmpty(prefix))
        {
            query = query.Where(template => template.Key.StartsWith(prefix));
        }

        if (language is { } only)
        {
            query = query.Where(template => template.Lang == only);
        }

        var rows = await query.OrderBy(template => template.Key).ThenBy(template => template.Lang)
            .Select(template => new { template.Key, template.Lang, template.Text })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new MessageTemplateList(rows.Select(row => MessageTemplateDto.Of(row.Key, row.Lang, row.Text)).ToList()));
    }

    private static async Task<Results<Ok<MessageTemplateDto>, NotFound, ValidationProblem>> UpdateAsync(
        MessageTemplateRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var language = default(Language);
        if (string.IsNullOrEmpty(request.Key))
        {
            errors["key"] = ["Required."];
        }

        if (!TryParseLanguage(request.Lang, out language))
        {
            errors["lang"] = ["uz, ru or en."];
        }

        var text = request.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
        {
            errors["text"] = [$"1 to {MaxTextLength} characters."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var key = request.Key!;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await db.MessageTemplates.IgnoreQueryFilters(Filters)
            .SingleOrDefaultAsync(template => template.Key == key && template.Lang == language && template.CookId == null, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        if (TextError(key, row.Text, text) is { } error)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["text"] = [error] });
        }

        var before = row.Text;
        row.Text = text;
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            Action = "template.update",
            Entity = "message_templates",
            EntityId = $"{key}:{LanguageName(language)}",
            Before = JsonSerializer.Serialize(new { text = before }),
            After = JsonSerializer.Serialize(new { text }),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(MessageTemplateDto.Of(key, language, text));
    }

    /// <summary>"Standartga qaytarish": the shared text goes back to the code catalog's text (no catalog entry: 404).</summary>
    private static async Task<Results<Ok<MessageTemplateDto>, NotFound, ValidationProblem>> ResetAsync(
        MessageTemplateRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(request.Key))
        {
            errors["key"] = ["Required."];
        }

        if (!TryParseLanguage(request.Lang, out var language))
        {
            errors["lang"] = ["uz, ru or en."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var key = request.Key!;
        if (!DefaultTemplates.TryGet(key, language, out var standard))
        {
            return TypedResults.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await db.MessageTemplates.IgnoreQueryFilters(Filters)
            .SingleOrDefaultAsync(template => template.Key == key && template.Lang == language && template.CookId == null, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        if (row.Text != standard)
        {
            var before = row.Text;
            row.Text = standard;
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = user.GetUserId(),
                Action = "template.reset",
                Entity = "message_templates",
                EntityId = $"{key}:{LanguageName(language)}",
                Before = JsonSerializer.Serialize(new { text = before }),
                After = JsonSerializer.Serialize(new { text = standard }),
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(MessageTemplateDto.Of(key, language, standard));
    }

    private static string? TextError(string key, string current, string text)
    {
        var expected = TemplatePlaceholders.Of(current);
        var found = TemplatePlaceholders.Of(text);
        if (!expected.SetEquals(found))
        {
            return expected.Count == 0
                ? "This text has no {placeholders}; do not add any."
                : $"Keep exactly these placeholders: {string.Join(", ", expected.Order().Select(name => "{" + name + "}"))}.";
        }

        if (ForbiddenWords.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return "The word for an address is \"manzil\"; \"ofis\" is not used.";
        }

        if (BotProfileLimits.ForTemplate(key) is { } limit)
        {
            // {name} becomes the cook's display name, up to BotProfileLimits.Name characters.
            var worstCase = text.Replace("{name}", new string('x', BotProfileLimits.Name), StringComparison.Ordinal).Length;
            if (worstCase > limit)
            {
                return $"At most {limit} characters once {{name}} is filled in (up to {BotProfileLimits.Name} characters).";
            }
        }

        return null;
    }

    private static bool TryParseLanguage(string? value, out Language language)
    {
        switch (value)
        {
            case "uz":
                language = Language.Uz;
                return true;
            case "ru":
                language = Language.Ru;
                return true;
            case "en":
                language = Language.En;
                return true;
            default:
                language = default;
                return false;
        }
    }

    private static string LanguageName(Language language) => language switch
    {
        Language.Ru => "ru",
        Language.En => "en",
        _ => "uz",
    };
}
