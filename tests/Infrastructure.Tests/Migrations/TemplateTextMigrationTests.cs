using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Migrations;

namespace Preppa.Infrastructure.Tests.Migrations;

/// <summary>
/// Step 15 (owner's clarification 1): a migration that changes shared template texts changes a row only while it still has
/// the old standard text. A text the owner edited in the admin panel stays, and the migrator logs a warning naming its
/// key. Rolling back uses the same guard. The migration here is the tests' own (<see cref="NewTestTexts"/>), over rows
/// they add, so a later change of the product's texts does not touch them. Each test has its own database: the fixture
/// database is shared and other tests read its templates.
/// </summary>
public sealed class TemplateTextMigrationTests(PostgresFixture fixture)
{
    private const string OwnerText = "Kirish: {value}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Up_ChangesStandardTexts_KeepsTheOwnersEdit_AndLogsItOnce()
    {
        await using var database = await DatabaseWithTestTextsAsync();
        var services = database.ServicesWithMigrationsOf(typeof(NewTestTexts).Assembly);
        await OwnerEditsAsync(database, "test.entrance", "uz", OwnerText);

        await services.ApplyMigrationsAsync(Ct, target: null, NewTestTexts.Changes);
        await services.ApplyMigrationsAsync(Ct, target: null, NewTestTexts.Changes); // the next start: nothing to apply, nothing to say

        Assert.Equal(OwnerText, await TextAsync(database, "test.entrance", "uz"));
        Assert.Equal("подъезд {value}", await TextAsync(database, "test.entrance", "ru"));
        Assert.Equal("{amount} so'm to'landi", await TextAsync(database, "test.paid", "uz"));
        Assert.Equal("{amount} сум", await TextAsync(database, "test.paid", "ru")); // not in the list

        var warning = Assert.Single(database.MigratorLogs);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("test.entrance (Uz)", warning.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(NewTestTexts), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OwnerText, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Down_RestoresStandardTexts_KeepsTheOwnersEdit()
    {
        await using var database = await DatabaseWithTestTextsAsync();
        var services = database.ServicesWithMigrationsOf(typeof(NewTestTexts).Assembly);
        await services.ApplyMigrationsAsync(Ct, target: null, NewTestTexts.Changes);
        await OwnerEditsAsync(database, "test.entrance", "uz", OwnerText);

        await MigrationDatabase.MigrateToAsync(services, Migration.InitialDatabase); // back before this assembly's one migration

        Assert.Equal(OwnerText, await TextAsync(database, "test.entrance", "uz"));
        Assert.Equal("вход {value}", await TextAsync(database, "test.entrance", "ru"));
        Assert.Equal("{amount} so'm", await TextAsync(database, "test.paid", "uz"));
    }

    /// <summary>
    /// Nobody edited a new database, so a warning there means that an entry of
    /// <see cref="TemplateTextChanges.ByMigration"/> does not have the real standard text as its old one.
    /// </summary>
    [Fact]
    public async Task ProductMigrations_NewDatabase_NoWarning()
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);

        await database.Services.ApplyMigrationsAsync(Ct);

        Assert.Empty(database.MigratorLogs);
    }

    /// <summary>
    /// Task 2's review: two pending migrations that change the same key and language leave it with the later one's text,
    /// so the kept-edit warning compares the row with that text (the earlier text is not the standard any more).
    /// </summary>
    [Fact]
    public void TwoPendingMigrations_ChangeOneKey_TheLaterTextIsTheStandard()
    {
        var byMigration = new Dictionary<Type, IReadOnlyList<TemplateTextChange>>
        {
            [typeof(FirstTextMigration)] = [new("bot.x", Language.Uz, "a", "b"), new("bot.y", Language.Ru, "c", "d")],
            [typeof(SecondTextMigration)] = [new("bot.x", Language.Uz, "b", "e")],
        };

        var changes = DatabaseMigrator.LastChanges(
            [("1_First", typeof(FirstTextMigration)), ("2_Schema", typeof(object)), ("3_Second", typeof(SecondTextMigration))], byMigration);

        Assert.Equal(
            [("3_Second", "bot.x", Language.Uz, "e"), ("1_First", "bot.y", Language.Ru, "d")],
            changes.Select(row => (row.Migration, row.Change.Key, row.Change.Lang, row.Change.New)).OrderBy(row => row.Key, StringComparer.Ordinal));
    }

    /// <summary>A text migration that is not listed in <see cref="TemplateTextChanges.ByMigration"/> fails instead of changing nothing.</summary>
    [Fact]
    public void UnlistedTextMigration_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new UnlistedTextMigration().UpOperations);
        Assert.Contains(nameof(UnlistedTextMigration), error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => new UnlistedTextMigration().DownOperations);
    }

    /// <summary>A database at the product's last migration, with the old standard texts of <see cref="NewTestTexts"/>.</summary>
    private async Task<MigrationDatabase> DatabaseWithTestTextsAsync()
    {
        var database = await MigrationDatabase.CreateAsync(fixture);
        await database.Services.ApplyMigrationsAsync(Ct);
        await database.ExecuteAsync("""
            INSERT INTO message_templates (key, lang, text) VALUES
                ('test.entrance', 'uz', '{value}-kirish'), ('test.entrance', 'ru', 'вход {value}'),
                ('test.paid', 'uz', '{amount} so''m'), ('test.paid', 'ru', '{amount} сум');
            """);
        return database;
    }

    /// <summary>What an owner's edit in the admin panel does to a shared template row.</summary>
    private static Task OwnerEditsAsync(MigrationDatabase database, string key, string lang, string text) => database.ExecuteAsync(
        $"UPDATE message_templates SET text = '{text}' WHERE cook_id IS NULL AND key = '{key}' AND lang = '{lang}'");

    private static async Task<string> TextAsync(MigrationDatabase database, string key, string lang) => Assert.Single(
        await database.ListAsync($"SELECT text FROM message_templates WHERE cook_id IS NULL AND key = '{key}' AND lang = '{lang}'"));

    private sealed class FirstTextMigration;

    private sealed class SecondTextMigration;

    /// <summary>A text migration someone forgot to list in <see cref="TemplateTextChanges.ByMigration"/>.</summary>
    private sealed class UnlistedTextMigration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => TemplateTextChanges.Up(migrationBuilder, this);

        protected override void Down(MigrationBuilder migrationBuilder) => TemplateTextChanges.Down(migrationBuilder, this);
    }

    /// <summary>
    /// The only migration of this assembly (EF finds it by its two attributes): what a text migration of the product looks
    /// like, except that it brings its own list.
    /// </summary>
    [DbContext(typeof(PreppaDbContext))]
    [Migration("99990101000000_NewTestTexts")]
    private sealed class NewTestTexts : Migration
    {
        internal static readonly IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> Changes =
            new Dictionary<Type, IReadOnlyList<TemplateTextChange>>
            {
                [typeof(NewTestTexts)] =
                [
                    new("test.entrance", Language.Uz, "{value}-kirish", "kirish {value}"),
                    new("test.entrance", Language.Ru, "вход {value}", "подъезд {value}"),
                    new("test.paid", Language.Uz, "{amount} so'm", "{amount} so'm to'landi"),
                ],
            };

        protected override void Up(MigrationBuilder migrationBuilder) => TemplateTextChanges.Up(migrationBuilder, this, Changes);

        protected override void Down(MigrationBuilder migrationBuilder) => TemplateTextChanges.Down(migrationBuilder, this, Changes);
    }
}
