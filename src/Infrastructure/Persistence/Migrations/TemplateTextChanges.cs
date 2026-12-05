using Microsoft.EntityFrameworkCore.Migrations;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Conventions;

namespace Oshpazim.Infrastructure.Persistence.Migrations;

/// <summary>A shared bot template text a migration changes: from the standard text before it to the new standard.</summary>
public sealed record TemplateTextChange(string Key, Language Lang, string Old, string New);

/// <summary>
/// Shared template texts changed by migrations (owner's decision, step 15). A row changes only while it still has the old
/// standard text: a text the owner edited in the admin panel stays, and <see cref="DatabaseMigrator"/> logs a warning for
/// each one it kept. Such a migration is listed in <see cref="ByMigration"/> and its <c>Up</c>/<c>Down</c> call
/// <see cref="Up"/>/<see cref="Down"/> (an unlisted one fails); the new texts go into <c>DefaultTemplates</c> in the same
/// commit (<c>DefaultTemplatesTests</c>).
/// </summary>
public static class TemplateTextChanges
{
    public static IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> ByMigration { get; } =
        new Dictionary<Type, IReadOnlyList<TemplateTextChange>>
        {
            // D1: entrance, floor and apartment labelled like the Mini App ("kirish 2", "4 этаж", "xonadon 17").
            [typeof(AddressDetailTexts)] =
            [
                new("cook.summary.entrance", Language.Uz, "{value}-kirish", "kirish {value}"),
                new("cook.summary.apartment", Language.Uz, "{value}-xonadon", "xonadon {value}"),
                new("cook.summary.floor", Language.Ru, "этаж {value}", "{value} этаж"),
            ],
        };

    /// <summary>Old → new on every listed row that still has the old text.</summary>
    public static void Up(MigrationBuilder builder, Migration migration)
    {
        foreach (var change in Of(migration))
        {
            builder.Sql(Update(change, from: change.Old, to: change.New));
        }
    }

    /// <summary>New → old on every listed row that still has the new text.</summary>
    public static void Down(MigrationBuilder builder, Migration migration)
    {
        foreach (var change in Of(migration))
        {
            builder.Sql(Update(change, from: change.New, to: change.Old));
        }
    }

    private static IReadOnlyList<TemplateTextChange> Of(Migration migration) =>
        ByMigration.TryGetValue(migration.GetType(), out var changes)
            ? changes
            : throw new InvalidOperationException($"{migration.GetType().Name} is not listed in {nameof(TemplateTextChanges)}.{nameof(ByMigration)}.");

    private static string Update(TemplateTextChange change, string from, string to) => $"""
        UPDATE message_templates SET text = {Literal(to)}
        WHERE cook_id IS NULL AND key = {Literal(change.Key)} AND lang = {Literal(SnakeCaseEnum.ToSnakeCase(change.Lang.ToString()))}
            AND text = {Literal(from)};
        """;

    private static string Literal(string text) => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
}
