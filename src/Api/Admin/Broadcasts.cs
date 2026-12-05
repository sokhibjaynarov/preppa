using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

/// <summary>
/// Limits a broadcast's recipients to the given cooks: null in production (everyone the audience covers). A test sets it
/// so a send in the shared database reaches only its own cooks (the way the jobs take <c>onlyCookIds</c>).
/// </summary>
public sealed class BroadcastRecipientScope
{
    public long[]? OnlyCookIds { get; set; }
}

/// <summary>One recipient: the cook and the private chat with the platform bot (the owner's Telegram id).</summary>
public sealed record BroadcastRecipient(long CookId, long ChatId);

/// <summary>Who a broadcast reaches and how its text is fingerprinted for "tested".</summary>
public sealed class Broadcasts(OshpazimDbContext db, BroadcastRecipientScope scope, TimeProvider time)
{
    public const int MaxTextLength = 4096;

    private static readonly string[] Filters = [TenantFilter.Name];

    /// <summary>SHA-256 hex of the exact text: a test counts only for the text it was sent with.</summary>
    public static string HashText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The audience's cooks that have a private chat with the platform bot (the owner user's Telegram id), one per chat.
    /// </summary>
    public async Task<IReadOnlyList<BroadcastRecipient>> RecipientsAsync(BroadcastAudience audience, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var cooks = db.Cooks.IgnoreQueryFilters(Filters).AsNoTracking();
        if (scope.OnlyCookIds is { } only)
        {
            cooks = cooks.Where(cook => only.Contains(cook.Id));
        }

        if (BroadcastAudiences.Statuses(audience)?.ToArray() is { } statuses)
        {
            cooks = cooks.Where(cook => statuses.Contains(cook.Status));
        }
        else
        {
            // BillingRules.IsOverdue in SQL: pending and due_at < now.
            var invoices = db.Invoices.IgnoreQueryFilters(Filters);
            cooks = cooks.Where(cook => invoices.Any(invoice =>
                invoice.CookId == cook.Id && invoice.Status == InvoiceStatus.Pending && invoice.DueAt < now));
        }

        var users = db.Users.IgnoreQueryFilters(Filters);
        var rows = await cooks
            .Join(users.Where(user => user.TelegramUserId != null && user.DeletedAt == null), cook => cook.OwnerUserId, user => user.Id,
                (cook, user) => new { CookId = cook.Id, ChatId = user.TelegramUserId!.Value })
            .OrderBy(row => row.CookId)
            .ToListAsync(cancellationToken);
        return [.. rows.DistinctBy(row => row.ChatId).Select(row => new BroadcastRecipient(row.CookId, row.ChatId))];
    }
}
