using System.Text;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// Bot texts from <c>message_templates</c> (SPEC "Texnik qoidalar"): the cook's own text first, then the shared
/// one; the requested language first, then Uzbek. <c>{name}</c>-style placeholders are filled in; the result is
/// plain text (no parse mode), so no escaping is needed.
/// </summary>
public sealed class BotTexts(OshpazimDbContext db, ILogger<BotTexts> logger)
{
    public async Task<string> GetAsync(
        string key,
        Language language,
        long? cookId,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] values)
    {
        // Platform code (webhooks, workers) runs without a tenant; the shared and this cook's rows are read explicitly.
        var candidates = await db.MessageTemplates
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(template => template.Key == key
                && (template.Lang == language || template.Lang == Language.Uz)
                && (template.CookId == null || template.CookId == cookId))
            .Select(template => new { template.Lang, template.CookId, template.Text })
            .ToListAsync(cancellationToken);

        var text = candidates
            .OrderByDescending(template => template.CookId is not null)
            .ThenByDescending(template => template.Lang == language)
            .Select(template => template.Text)
            .FirstOrDefault();
        if (text is null)
        {
            logger.LogWarning("Bot text {Key} is missing from message_templates.", key);
            text = key;
        }

        return Fill(text, values);
    }

    /// <summary>
    /// Every text whose key starts with <paramref name="prefix"/>, in one query, by the same precedence as
    /// <see cref="GetAsync"/>. Fill them with <see cref="Fill(string, (string Name, string Value)[])"/>.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(
        string prefix, Language language, long? cookId, CancellationToken cancellationToken)
    {
        var rows = await db.MessageTemplates
            .IgnoreQueryFilters([TenantFilter.Name])
            .AsNoTracking()
            .Where(template => template.Key.StartsWith(prefix)
                && (template.Lang == language || template.Lang == Language.Uz)
                && (template.CookId == null || template.CookId == cookId))
            .Select(template => new { template.Key, template.Lang, template.CookId, template.Text })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => row.Key)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(row => row.CookId is not null).ThenByDescending(row => row.Lang == language).First().Text);
    }

    public static Language LanguageOf(string? telegramLanguageCode) =>
        string.Equals(telegramLanguageCode, "ru", StringComparison.OrdinalIgnoreCase) ? Language.Ru : Language.Uz;

    public static string Fill(string text, params (string Name, string Value)[] values)
    {
        if (values.Length == 0)
        {
            return text;
        }

        var builder = new StringBuilder(text);
        foreach (var (name, value) in values)
        {
            builder.Replace("{" + name + "}", value);
        }

        return builder.ToString();
    }
}
