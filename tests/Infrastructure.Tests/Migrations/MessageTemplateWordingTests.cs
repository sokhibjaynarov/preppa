using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Users;

namespace Preppa.Infrastructure.Tests.Migrations;

/// <summary>SPEC "Manzillar va xarita": the word is "manzil"; no bot text says "ofis"/"офис" or uses {office}.</summary>
public sealed class MessageTemplateWordingTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NoTemplateMentionsOffices()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var offending = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => EF.Functions.ILike(template.Text, "%ofis%")
                || EF.Functions.ILike(template.Text, "%офис%")
                || EF.Functions.ILike(template.Text, "%{office%")
                || EF.Functions.ILike(template.Key, "%office%"))
            .Select(template => template.Key)
            .ToListAsync(Ct);

        Assert.Empty(offending);
    }

    /// <summary>Credit ("nasiya") is gone (owner, 2026-12-07): no bot text speaks of debt or credit.</summary>
    [Fact]
    public async Task NoTemplateMentionsDebtOrCredit()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var offending = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => EF.Functions.ILike(template.Text, "%qarz%")
                || EF.Functions.ILike(template.Text, "%nasiya%")
                || EF.Functions.ILike(template.Text, "%долг%")
                || EF.Functions.ILike(template.Text, "%кредит%")
                || EF.Functions.ILike(template.Key, "%debt%")
                || EF.Functions.ILike(template.Key, "%credit%"))
            .Select(template => template.Key)
            .ToListAsync(Ct);

        Assert.Empty(offending);
    }

    /// <summary>The platform bot's welcome since 19-qadam: delivery fees are counted, there are no bonuses.</summary>
    [Fact]
    public async Task PlatformWelcome_SpeaksOfOrdersDeliveryFeesAndPayments()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var welcome = await db.MessageTemplates.IgnoreQueryFilters()
            .Where(template => template.Key == "platform.welcome" && template.CookId == null && template.Lang == Language.Uz)
            .Select(template => template.Text)
            .SingleAsync(Ct);

        Assert.Contains("buyurtmalar, yetkazish narxi va to'lovlar", welcome, StringComparison.Ordinal);
        Assert.DoesNotContain("bonus", welcome, StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// Step 18: the English texts follow the same rules in English words: no "office", and no "debt", "credit", "loan" or
    /// "owe" (the unpaid amount is "unpaid"). Whole words, case ignored.
    /// </summary>
    [Fact]
    public async Task EnglishTextsSayNeitherOfficeNorDebt()
    {
        await using var db = fixture.CreateContext(cookId: null);
        var forbidden = new Regex(@"\b(office|offices|debt|debts|credit|loan|loans|owe|owes|owed|owing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var texts = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => template.CookId == null && template.Lang == Language.En)
            .Select(template => new { template.Key, template.Text })
            .ToListAsync(Ct);

        Assert.NotEmpty(texts);
        Assert.Empty(texts.Where(template => forbidden.IsMatch(template.Text)).Select(template => template.Key));
    }

    [Fact]
    public async Task LocationFallbackTextsExistInEveryLanguage()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var keys = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => template.CookId == null && template.Key.StartsWith("bot.location_"))
            .Select(template => template.Key)
            .ToListAsync(Ct);

        // received goes with the keyboard removal; return carries the Mini App button (one markup per message).
        string[] expected = ["bot.location_received", "bot.location_request", "bot.location_request.button", "bot.location_return", "bot.location_return.button"];
        Assert.Equal(expected.SelectMany(key => new[] { key, key, key }), keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// "ещё 1 заказ(а)", "пробный период 21 дней": a Russian noun after a count takes a different form for 1, 2–4 and 5+,
    /// so a Russian template puts the caption before the number or a unit that never changes after it ("5 сум", "5 мин.").
    /// </summary>
    [Fact]
    public async Task RussianTextsPutNoDeclinableNounAfterACount()
    {
        await using var db = fixture.CreateContext(cookId: null);
        var nounAfterCount = new Regex(
            @"\{(count|left|orders|customers|threshold|qty|days|trial_days)\}\s+(?!сум|шт\.|мин\.|дн\.|этаж)[а-яё(]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var texts = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => template.CookId == null && template.Lang == Language.Ru)
            .Select(template => new { template.Key, template.Text })
            .ToListAsync(Ct);

        Assert.Empty(texts.Where(template => nounAfterCount.IsMatch(template.Text) || template.Text.Contains("заказ(а)", StringComparison.Ordinal))
            .Select(template => template.Key).Order(StringComparer.Ordinal));
    }
}
