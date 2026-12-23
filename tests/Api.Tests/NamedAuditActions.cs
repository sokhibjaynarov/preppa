using System.Collections.Frozen;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Preppa.Domain.Platform;

namespace Preppa.Api.Tests;

/// <summary>
/// Every action the API writes to <c>audit_log</c> has a name in the admin panel (<c>audit.action.&lt;action&gt;</c> in
/// web/admin/src/i18n), else the owner reads its code and cannot filter by it. So has every reason the server gives itself
/// (<c>audit.reason.&lt;code&gt;</c>). Every context of a test host has this interceptor, so the first test that writes one
/// without a text fails, however the row was made.
/// </summary>
/// <remarks>The names are read from uz.ts; the panel's own tests keep ru.ts and en.ts equal to it.</remarks>
internal sealed partial class NamedAuditActions : SaveChangesInterceptor
{
    public static readonly NamedAuditActions Instance = new();

    private readonly FrozenSet<string> named = NameKey().Matches(File.ReadAllText(PanelTexts())).Select(match => match.Groups["key"].Value).ToFrozenSet();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Check(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Check(DbContext? context)
    {
        var unnamed = context?.ChangeTracker.Entries<AuditLogEntry>()
            .Where(entry => entry.State == EntityState.Added)
            .SelectMany(entry => Keys(entry.Entity))
            .FirstOrDefault(key => !named.Contains(key));
        if (unnamed is not null)
        {
            throw new InvalidOperationException(
                $"An audit row needs '{unnamed}', and the admin panel has no such text: add it to web/admin/src/i18n/uz.ts, ru.ts and en.ts.");
        }
    }

    private static IEnumerable<string> Keys(AuditLogEntry row)
    {
        yield return $"audit.action.{row.Action}";

        // The server's own reason: in `after` for an automatic status change, in the column where no admin typed one.
        var reason = row.Action == "cook.status_auto" ? JsonNode.Parse(row.After ?? "null")?["reason"]?.GetValue<string>()
            : row.ActorType is AuditActorType.Owner or AuditActorType.Support ? null
            : row.Reason;
        if (reason is not null)
        {
            yield return $"audit.reason.{reason}";
        }
    }

    private static string PanelTexts()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Preppa.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("Repository root not found."), "web", "admin", "src", "i18n", "uz.ts");
    }

    [GeneratedRegex(@"'(?<key>audit\.(action|reason)\.[a-z_.]+)'")]
    private static partial Regex NameKey();
}
