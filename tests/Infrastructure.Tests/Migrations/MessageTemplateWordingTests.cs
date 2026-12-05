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

        Assert.Equal(8, keys.Count);
    }
}
