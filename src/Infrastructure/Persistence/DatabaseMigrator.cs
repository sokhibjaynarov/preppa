using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Oshpazim.Infrastructure.Persistence.Migrations;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    /// <param name="target">Tests only: stop at this migration (its id); null applies every pending one.</param>
    public static async Task ApplyMigrationsAsync(this IServiceProvider services, CancellationToken cancellationToken, string? target = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken))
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
        await LogKeptTemplateTextsAsync(db, pending, logger, cancellationToken);
    }

    /// <summary>
    /// A warning for each shared template that a just-applied text migration (<see cref="TemplateTextChanges"/>) left alone
    /// because the owner had edited it. Key, language and migration only: the text itself is not logged.
    /// </summary>
    private static async Task LogKeptTemplateTextsAsync(
        OshpazimDbContext db, IReadOnlyList<string> applied, ILogger logger, CancellationToken cancellationToken)
    {
        var migrations = db.GetService<IMigrationsAssembly>().Migrations;
        var changes = LastChanges(applied.Select(id => (id, migrations[id].AsType())), TemplateTextChanges.ByMigration);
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
