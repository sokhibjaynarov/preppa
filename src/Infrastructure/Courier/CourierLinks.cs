using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Orders;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Infrastructure.Courier;

/// <summary>
/// What one courier request may touch (step 13): the link's cook, menu and addresses. Every courier query is narrowed
/// by it on top of the cook's tenant filter. <see cref="AddressIds"/> null means all of the menu's addresses.
/// </summary>
public sealed record CourierScope(long LinkId, long CookId, long MenuId, long[]? AddressIds, string? CourierName, DateTimeOffset ExpiresAt)
{
    public bool Covers(long addressId) => AddressIds is null || AddressIds.Contains(addressId);
}

public enum CourierLinkError
{
    NotFound,

    /// <summary>A link is made once orders are taken: the menu must be closed.</summary>
    MenuNotClosed,
    NoAddresses,

    /// <summary>An address with no live order on this menu (or another cook's).</summary>
    UnknownAddress,

    /// <summary>The address is already on another active link of this menu (decision 3).</summary>
    AddressAlreadyAssigned,
    InvalidName,
}

public sealed record CourierLinkResult(CourierLink? Link, CourierLinkError? Error = null);

/// <summary>
/// The cook's courier links (SPEC "Kuryer" 1–2, step 13 decisions 3, 4, 17): for a closed menu and chosen addresses,
/// 24 hours, an address on at most one active link at a time (two couriers split the addresses). Revoking clears the
/// token; a link row is never deleted (payments name it). Every change is in <c>audit_log</c> (no token in it).
/// </summary>
public sealed class CourierLinks(OshpazimDbContext db, TimeProvider clock)
{
    private long CookId => db.CurrentCookId ?? throw new InvalidOperationException("Courier links need the cook's tenant.");

    /// <summary>The menu's addresses that have a live (not cancelled) order: what a link can cover.</summary>
    public Task<List<long>> MenuAddressIdsAsync(long menuId, CancellationToken cancellationToken) =>
        db.Orders.Where(order => order.MenuId == menuId && order.Status != OrderStatus.Cancelled
                && order.Fulfillment == OrderFulfillment.Delivery && order.AddressId != null)
            .Select(order => order.AddressId!.Value).Distinct().OrderBy(id => id).ToListAsync(cancellationToken);

    public async Task<CourierLinkResult> CreateAsync(
        long menuId, IReadOnlyCollection<long> addressIds, string? courierName, long actorUserId, CancellationToken cancellationToken)
    {
        if (!CourierLinkRules.ValidName(courierName))
        {
            return new CourierLinkResult(null, CourierLinkError.InvalidName);
        }

        var ids = addressIds.Distinct().Order().ToArray();
        if (ids.Length == 0)
        {
            return new CourierLinkResult(null, CourierLinkError.NoAddresses);
        }

        var cookId = CookId;
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Two "Kuryerga havola" at once must not both take an address: the menu row serializes link creation.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menus WHERE id = {menuId} AND cook_id = {cookId} FOR UPDATE", cancellationToken);
        var status = await db.DailyMenus.Where(menu => menu.Id == menuId).Select(menu => (MenuStatus?)menu.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return new CourierLinkResult(null, CourierLinkError.NotFound);
        }

        if (status is not (MenuStatus.Closed or MenuStatus.Delivered))
        {
            return new CourierLinkResult(null, CourierLinkError.MenuNotClosed);
        }

        var known = await MenuAddressIdsAsync(menuId, cancellationToken);
        if (ids.Except(known).Any())
        {
            return new CourierLinkResult(null, CourierLinkError.UnknownAddress);
        }

        var active = await db.CourierLinks.AsNoTracking()
            .Where(link => link.MenuId == menuId && link.Token != null && link.ExpiresAt > now)
            .Select(link => link.AddressIds)
            .ToListAsync(cancellationToken);
        if (active.Any(other => CourierLinkRules.Overlaps(other, ids)))
        {
            return new CourierLinkResult(null, CourierLinkError.AddressAlreadyAssigned);
        }

        var created = new CourierLink
        {
            CookId = cookId,
            MenuId = menuId,
            CourierName = string.IsNullOrWhiteSpace(courierName) ? null : courierName.Trim(),
            AddressIds = ids,
            Token = CourierLinkRules.NewToken(),
            ExpiresAt = now + CourierLinkRules.Lifetime,
            CreatedAt = now,
        };
        db.CourierLinks.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLog.Add(Audit(actorUserId, cookId, "courier_link_created", created.Id, before: null, after: new JsonObject
        {
            ["menu_id"] = menuId,
            ["address_ids"] = new JsonArray(ids.Select(id => (JsonNode)id).ToArray()),
            ["courier_name"] = created.CourierName,
            ["expires_at"] = created.ExpiresAt,
        }, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CourierLinkResult(created);
    }

    /// <summary>The page stops opening at once; already revoked or expired: nothing to do (no second audit row).</summary>
    public async Task<CourierLinkResult> RevokeAsync(long linkId, long actorUserId, CancellationToken cancellationToken)
    {
        var link = await db.CourierLinks.FirstOrDefaultAsync(row => row.Id == linkId, cancellationToken);
        if (link is null)
        {
            return new CourierLinkResult(null, CourierLinkError.NotFound);
        }

        if (link.Token is null)
        {
            return new CourierLinkResult(link);
        }

        var now = clock.GetUtcNow();
        link.Token = null;
        link.RevokedAt = now;
        db.AuditLog.Add(Audit(actorUserId, link.CookId, "courier_link_revoked", link.Id,
            before: new JsonObject { ["revoked_at"] = null }, after: new JsonObject { ["revoked_at"] = now }, now));
        await db.SaveChangesAsync(cancellationToken);
        return new CourierLinkResult(link);
    }

    /// <summary>
    /// The courier's way in: the active link with this token (not revoked, not expired), or null. Platform code: the
    /// request has no cook yet, so the tenant filter is ignored here explicitly and only here.
    /// </summary>
    public static async Task<CourierScope?> FindActiveAsync(
        OshpazimDbContext db, string? token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!CourierLinkRules.LooksLikeToken(token))
        {
            return null;
        }

        var link = await db.CourierLinks.AsNoTracking().IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Token == token && row.RevokedAt == null && row.ExpiresAt > now)
            .Select(row => new { row.Id, row.CookId, row.MenuId, row.AddressIds, row.CourierName, row.ExpiresAt })
            .FirstOrDefaultAsync(cancellationToken);
        return link is null ? null : new CourierScope(link.Id, link.CookId, link.MenuId, link.AddressIds, link.CourierName, link.ExpiresAt);
    }

    private static AuditLogEntry Audit(
        long actorUserId, long cookId, string action, long linkId, JsonObject? before, JsonObject after, DateTimeOffset now) => new()
    {
        ActorType = AuditActorType.Cook,
        ActorUserId = actorUserId,
        CookId = cookId,
        Action = action,
        Entity = "courier_link",
        EntityId = linkId.ToString(CultureInfo.InvariantCulture),
        Before = before?.ToJsonString(),
        After = after.ToJsonString(),
        CreatedAt = now,
    };
}
