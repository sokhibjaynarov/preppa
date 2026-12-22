using Microsoft.EntityFrameworkCore.Migrations;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Conventions;

namespace Preppa.Infrastructure.Persistence.Migrations;

/// <summary>A shared bot template text a migration changes: from the standard text before it to the new standard.</summary>
public sealed record TemplateTextChange(string Key, Language Lang, string Old, string New);

/// <summary>
/// Shared template texts changed by migrations (owner's decision, step 15). A row changes only while it still has the old
/// standard text: a text the owner edited in the admin panel stays, and <see cref="DatabaseMigrator"/> logs a warning for
/// each one it kept. Such a migration is listed in <see cref="ByMigration"/> and its <c>Up</c>/<c>Down</c> call the
/// <c>Up</c>/<c>Down</c> here (an unlisted one fails); the new texts go into <c>DefaultTemplates</c> in the same
/// commit (<c>DefaultTemplatesTests</c>). The entry of a released migration is history and is never edited: databases
/// already ran it, so a later change to the same text is a new migration with its own entry (old = this one's new).
/// </summary>
public static class TemplateTextChanges
{
    /// <summary>
    /// Empty: the text migrations before 2026-12-18 are part of the <see cref="Baseline"/>, which writes their new texts. An
    /// entry looks like <c>[typeof(NewCookText)] = [new("owner.new_cook", Language.Uz, "old standard", "new standard")]</c>.
    /// </summary>
    public static IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> ByMigration { get; } =
        new Dictionary<Type, IReadOnlyList<TemplateTextChange>>();

    /// <summary>Old → new on every listed row that still has the old text.</summary>
    public static void Up(MigrationBuilder builder, Migration migration) => Up(builder, migration, ByMigration);

    /// <param name="byMigration">The list to read; another one than <see cref="ByMigration"/> only in tests.</param>
    internal static void Up(
        MigrationBuilder builder, Migration migration, IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> byMigration)
    {
        foreach (var change in Of(migration, byMigration))
        {
            builder.Sql(Update(change, from: change.Old, to: change.New));
        }
    }

    /// <summary>New → old on every listed row that still has the new text.</summary>
    public static void Down(MigrationBuilder builder, Migration migration) => Down(builder, migration, ByMigration);

    /// <param name="byMigration">The list to read; another one than <see cref="ByMigration"/> only in tests.</param>
    internal static void Down(
        MigrationBuilder builder, Migration migration, IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> byMigration)
    {
        foreach (var change in Of(migration, byMigration))
        {
            builder.Sql(Update(change, from: change.New, to: change.Old));
        }
    }

    private static IReadOnlyList<TemplateTextChange> Of(
        Migration migration, IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> byMigration) =>
        byMigration.TryGetValue(migration.GetType(), out var changes)
            ? changes
            : throw new InvalidOperationException($"{migration.GetType().Name} is not listed in {nameof(TemplateTextChanges)}.{nameof(ByMigration)}.");

    private static string Update(TemplateTextChange change, string from, string to) => $"""
        UPDATE message_templates SET text = {Literal(to)}
        WHERE cook_id IS NULL AND key = {Literal(change.Key)} AND lang = {Literal(SnakeCaseEnum.ToSnakeCase(change.Lang.ToString()))}
            AND text = {Literal(from)};
        """;

    private static string Literal(string text) => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
}
