using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Infrastructure.Persistence;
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

    /// <summary>
    /// Keys whose Russian text legitimately keeps no Cyrillic letters: <c>language.button_uz</c> is the Uzbek language's
    /// own name ("O'zbekcha"), the same in both rows of the language picker. <c>menu_post.set_items</c> (step 17) is an arrow
    /// and the set's dish names only ("↳ {items}").
    /// </summary>
    private static readonly string[] NoCyrillicRequired = ["owner.errors.item", "language.button_uz", "menu_post.set_items"];

    [Fact]
    public async Task CatalogEqualsMigratedSharedTemplates()
    {
        // A database of its own: other tests insert shared templates into the fixture database.
        var name = $"templates_{Guid.NewGuid():N}";
        await ExecuteAsync(fixture.ConnectionString, $"CREATE DATABASE {name}");
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        List<Oshpazim.Domain.Platform.MessageTemplate> rows;
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })
                .Build();
            await using var services = new ServiceCollection()
                .AddSingleton<IConfiguration>(configuration)
                .AddInfrastructure()
                .BuildServiceProvider(validateScopes: true);
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.Database.MigrateAsync(Ct);
            rows = await db.MessageTemplates
                .IgnoreQueryFilters()
                .Where(template => template.CookId == null)
                .ToListAsync(Ct);
        }
        finally
        {
            await ExecuteAsync(fixture.ConnectionString, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }

        AssertCatalogMatches([.. rows.Select(row => (row.Key, row.Lang, row.Text))]);
    }

    /// <summary>
    /// The comparison itself must be two-way per (key, language): a shared template seeded in one language only, or a
    /// catalog key the database lacks in one language, fails it.
    /// </summary>
    [Fact]
    public void CatalogComparison_FailsWhenOneLanguageRowIsMissing()
    {
        var complete = CatalogRows();
        AssertCatalogMatches(complete);

        var withoutRu = complete.Where(row => !(row.Key == "platform.help" && row.Lang == Language.Ru)).ToList();
        var withoutUz = complete.Where(row => !(row.Key == "platform.help" && row.Lang == Language.Uz)).ToList();

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCatalogMatches(withoutRu));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertCatalogMatches(withoutUz));
    }

    /// <summary>
    /// Every database (key, lang) row has the same text in the catalog, and every catalog key has both an <c>uz</c> and a
    /// <c>ru</c> row in the database: the two sets of (key, lang) pairs are equal.
    /// </summary>
    private static void AssertCatalogMatches(IReadOnlyCollection<(string Key, Language Lang, string Text)> rows)
    {
        Assert.NotEmpty(rows);
        Assert.Equal(rows.Count, rows.Select(row => (row.Key, row.Lang)).Distinct().Count());

        foreach (var row in rows)
        {
            Assert.True(DefaultTemplates.TryGet(row.Key, row.Lang, out var text), $"{row.Key}/{row.Lang} is missing from the catalog");
            Assert.Equal(text, row.Text);
        }

        var inDatabase = rows.Select(row => Pair(row.Key, row.Lang)).Order(StringComparer.Ordinal);
        var inCatalog = CatalogRows().Select(row => Pair(row.Key, row.Lang)).Order(StringComparer.Ordinal);
        Assert.Equal(inCatalog, inDatabase);
    }

    private static List<(string Key, Language Lang, string Text)> CatalogRows() =>
    [
        .. DefaultTemplates.Keys.SelectMany(key => new[] { Language.Uz, Language.Ru }.Select(lang =>
        {
            Assert.True(DefaultTemplates.TryGet(key, lang, out var text));
            return (key, lang, text);
        })),
    ];

    private static string Pair(string key, Language lang) => $"{key}/{lang}";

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

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    [GeneratedRegex(@"\p{IsCyrillic}")]
    private static partial Regex Cyrillic();
}
