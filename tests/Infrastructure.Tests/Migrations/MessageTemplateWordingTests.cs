using Microsoft.EntityFrameworkCore;

namespace Oshpazim.Infrastructure.Tests.Migrations;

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

    [Fact]
    public async Task LocationFallbackTextsExistInBothLanguages()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var keys = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => template.CookId == null && template.Key.StartsWith("bot.location_"))
            .Select(template => template.Key)
            .ToListAsync(Ct);

        // received goes with the keyboard removal; return carries the Mini App button (one markup per message).
        string[] expected = ["bot.location_received", "bot.location_request", "bot.location_request.button", "bot.location_return", "bot.location_return.button"];
        Assert.Equal(expected.SelectMany(key => new[] { key, key }), keys.Order(StringComparer.Ordinal));
    }
}
