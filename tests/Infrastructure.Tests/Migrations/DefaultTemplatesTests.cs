using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Tests.Migrations;

/// <summary>
/// <see cref="DefaultTemplates"/> is the "standard text" of every shared bot template and must equal the migrated
/// database. A migration that adds or changes a shared template fails this test until the catalog is regenerated
/// (<c>tools/dev-seed/export-templates.cs</c>).
/// </summary>
public sealed partial class DefaultTemplatesTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Keys whose Russian text legitimately keeps no Cyrillic letters.</summary>
    private static readonly string[] NoCyrillicRequired = ["owner.errors.item"];

    [Fact]
    public async Task CatalogEqualsMigratedSharedTemplates()
    {
        await using var db = fixture.CreateContext(cookId: null);
        var rows = await db.MessageTemplates
            .IgnoreQueryFilters()
            .Where(template => template.CookId == null)
            .ToListAsync(Ct);

        Assert.Equal(rows.Count, rows.Select(row => (row.Key, row.Lang)).Distinct().Count());
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            Assert.True(DefaultTemplates.TryGet(row.Key, row.Lang, out var text), $"{row.Key}/{row.Lang} is missing from the catalog");
            Assert.Equal(row.Text, text);
        }

        var dbKeys = rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(dbKeys.Order(StringComparer.Ordinal), DefaultTemplates.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryCatalogKeyHasBothLanguagesWithSamePlaceholders()
    {
        Assert.NotEmpty(DefaultTemplates.Keys);

        foreach (var key in DefaultTemplates.Keys)
        {
            Assert.True(DefaultTemplates.TryGet(key, Language.Uz, out var uz), $"{key} has no uz text");
            Assert.True(DefaultTemplates.TryGet(key, Language.Ru, out var ru), $"{key} has no ru text");
            Assert.False(string.IsNullOrWhiteSpace(uz), $"{key} uz is empty");
            Assert.False(string.IsNullOrWhiteSpace(ru), $"{key} ru is empty");
            Assert.True(
                TemplatePlaceholders.Of(uz).SetEquals(TemplatePlaceholders.Of(ru)),
                $"{key}: placeholders differ between uz and ru");

            if (!NoCyrillicRequired.Contains(key))
            {
                Assert.True(Cyrillic().IsMatch(ru), $"{key}: ru text has no Cyrillic letter");
            }
        }
    }

    [GeneratedRegex(@"\p{IsCyrillic}")]
    private static partial Regex Cyrillic();
}
