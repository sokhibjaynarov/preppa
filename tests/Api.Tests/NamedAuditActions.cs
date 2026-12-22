using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Preppa.Domain.Platform;

namespace Preppa.Api.Tests;

/// <summary>
/// Every action the API writes to <c>audit_log</c> has a name in the admin panel (<c>audit.action.&lt;action&gt;</c> in
/// web/admin/src/i18n), else the owner reads its code and cannot filter by it. Every context of a test host has this
/// interceptor, so the first test that writes an action without a name fails, however the row was made.
/// </summary>
/// <remarks>The names are read from uz.ts; the panel's own tests keep ru.ts and en.ts equal to it.</remarks>
internal sealed partial class NamedAuditActions : SaveChangesInterceptor
{
    public static readonly NamedAuditActions Instance = new();

    private readonly FrozenSet<string> named = NameKey().Matches(File.ReadAllText(PanelTexts())).Select(match => match.Groups["action"].Value).ToFrozenSet();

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
            .Select(entry => entry.Entity.Action)
            .FirstOrDefault(action => !named.Contains(action));
        if (unnamed is not null)
        {
            throw new InvalidOperationException(
                $"The audit action '{unnamed}' has no name in the admin panel: add 'audit.action.{unnamed}' to web/admin/src/i18n/uz.ts, ru.ts and en.ts.");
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

    [GeneratedRegex(@"'audit\.action\.(?<action>[a-z_.]+)'")]
    private static partial Regex NameKey();
}
