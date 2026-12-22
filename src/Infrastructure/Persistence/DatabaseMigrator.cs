using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Preppa.Infrastructure.Persistence.Migrations;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    /// <summary>The way out for a database with nothing to keep: the commands of CLAUDE.md, "Reset the local database".</summary>
    private const string ResetLocalDatabase =
        "A local database with nothing to keep: stop what uses it, then run \"dotnet ef database drop --force --project src/Infrastructure\" "
        + "and \"dotnet ef database update --project src/Infrastructure\".";

    /// <summary>
    /// Applies the pending migrations, creating the database when it does not exist. Refuses a database that the
    /// <see cref="Baseline"/> would be run on although it is not a new one (<see cref="AppliedMigrationsAsync"/>).
    /// </summary>
    /// <param name="target">Tests only: stop at this migration (its id); null applies every pending one.</param>
    public static Task ApplyMigrationsAsync(this IServiceProvider services, CancellationToken cancellationToken, string? target = null) =>
        services.ApplyMigrationsAsync(cancellationToken, target, TemplateTextChanges.ByMigration);

    /// <param name="textChanges">The text changes to report kept owner edits of; another list than the product's only in tests.</param>
    internal static async Task ApplyMigrationsAsync(
        this IServiceProvider services, CancellationToken cancellationToken, string? target,
        IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> textChanges)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var applied = await AppliedMigrationsAsync(db, cancellationToken);
        var pending = db.Database.GetMigrations().Except(applied)
            .Where(id => target is null || string.CompareOrdinal(id, target) <= 0)
            .ToList();
        if (target is null)
        {
            await db.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            await db.GetService<IMigrator>().MigrateAsync(target, cancellationToken);
        }

        var logger = (services.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance).CreateLogger(typeof(DatabaseMigrator).FullName!);
        await LogKeptTemplateTextsAsync(db, pending, textChanges, logger, cancellationToken);
    }

    /// <summary>
    /// The ids in the database's history (none when it is new or does not exist yet), unless the database is refused. The
    /// baseline makes every table, so it is only for a new database. EF would run it on any database without its id in the
    /// history, and fail on the first table that is already there with an error that does not say what to do. Two kinds are
    /// refused here instead, before anything is written: one that stopped among the fifty migrations the baseline joins,
    /// which this version no longer has, and one with tables but no history.
    /// </summary>
    /// <exception cref="InvalidOperationException">Such a database; the message says what to do.</exception>
    private static async Task<IReadOnlyList<string>> AppliedMigrationsAsync(PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.GetService<IRelationalDatabaseCreator>().ExistsAsync(cancellationToken))
        {
            return [];
        }

        // The tables first, the history second. Another instance that is just applying the baseline commits its tables and
        // its history row together, so whoever sees the tables also finds the row; the other way round it could be missed.
        var hasTables = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_tables WHERE schemaname = current_schema() AND tablename <> {HistoryRepository.DefaultTableName}) AS "Value"
            """).SingleAsync(cancellationToken);
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
        if (applied.Contains(Baseline.Id))
        {
            return applied;
        }

        if (applied.Count > 0)
        {
            throw new InvalidOperationException(
                $"The migration history of this database stops at {applied.Max(StringComparer.Ordinal)}, before {Baseline.Id}. The migrations it "
                + "still needs are not in this version any more: they are part of its baseline, which is only for a new database. Nothing was "
                + "changed. To keep the data, first bring it up to date with commit 4b06e76, the last one that has them all (check it out and run "
                + "\"dotnet ef database update --project src/Infrastructure\"), then start this version again. " + ResetLocalDatabase);
        }

        if (hasTables)
        {
            throw new InvalidOperationException(
                $"This database has tables but no migration history (\"{HistoryRepository.DefaultTableName}\" is missing or empty), so nobody can "
                + "tell which migrations it has had. Nothing was changed. If it is a restored backup, restore it whole: the history is in "
                + "the backup too. " + ResetLocalDatabase);
        }

        return applied;
    }

    /// <summary>
    /// A warning for each shared template that a just-applied text migration (<see cref="TemplateTextChanges"/>) left alone
    /// because the owner had edited it. Key, language and migration only: the text itself is not logged.
    /// </summary>
    private static async Task LogKeptTemplateTextsAsync(
        PreppaDbContext db, IReadOnlyList<string> applied, IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> textChanges,
        ILogger logger, CancellationToken cancellationToken)
    {
        var migrations = db.GetService<IMigrationsAssembly>().Migrations;
        var changes = LastChanges(applied.Select(id => (id, migrations[id].AsType())), textChanges);
        if (changes.Count == 0)
        {
            return;
        }

        var keys = changes.Select(row => row.Change.Key).Distinct().ToList();
        var texts = await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(template => template.CookId == null && keys.Contains(template.Key))
            .Select(template => new { template.Key, template.Lang, template.Text })
            .ToListAsync(cancellationToken);
        foreach (var (migration, change) in changes)
        {
            var row = texts.SingleOrDefault(template => template.Key == change.Key && template.Lang == change.Lang);
            if (row is not null && row.Text != change.New)
            {
                logger.LogWarning(
                    "Shared template {Key} ({Lang}) keeps the owner's edited text: migration {Migration} did not change it.",
                    change.Key, change.Lang, migration);
            }
        }
    }

    /// <summary>
    /// The text changes of the applied migrations (in the order they were applied), one per key and language: the last
    /// one decides the text, since a later migration may change the same text again.
    /// </summary>
    internal static List<(string Migration, TemplateTextChange Change)> LastChanges(
        IEnumerable<(string Id, Type Type)> applied, IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> byMigration) =>
        applied
            .SelectMany(migration => byMigration.TryGetValue(migration.Type, out var list)
                ? list.Select(change => (Migration: migration.Id, Change: change))
                : [])
            .GroupBy(row => (row.Change.Key, row.Change.Lang))
            .Select(group => group.Last())
            .ToList();
}
