using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Store;

/// <summary>
/// The carts of the cooks' sites (<see cref="WebCart"/>): saved by a visitor, read by the customer's Mini App and by the bot,
/// remembered on the order. A token opens a cart only at its own cook.
/// </summary>
public static class StoreCarts
{
    /// <summary>What <c>?start=</c> and <c>?startapp=</c> carry in front of a cart's token.</summary>
    public const string PayloadPrefix = "w_";

    /// <summary>The cart's token: a new one, or the one this visitor's cart has already.</summary>
    internal static async Task<string> SaveAsync(
        PreppaDbContext db, long cookId, long menuId, IEnumerable<WebCartLine> lines, Guid clientRequestId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (token, json, expiresAt) = (WebCart.NewToken(), WebCart.Write(lines), now + WebCart.Lifetime);

        // The composite foreign key (menu_id, cook_id) refuses another cook's menu.
        var saved = await db.Database.SqlQuery<string>($"""
            INSERT INTO web_carts (cook_id, menu_id, token, lines, client_request_id, expires_at)
            VALUES ({cookId}, {menuId}, {token}, {json}::jsonb, {clientRequestId}, {expiresAt})
            ON CONFLICT (cook_id, client_request_id)
            DO UPDATE SET menu_id = EXCLUDED.menu_id, lines = EXCLUDED.lines, expires_at = EXCLUDED.expires_at
            RETURNING token AS "Value"
            """).ToListAsync(cancellationToken);
        return saved.Single();
    }

    /// <summary>
    /// The live cart of a token under the scope's cook; null: none, too old, or another cook's. The first read is counted:
    /// this visitor came through to Telegram.
    /// </summary>
    internal static async Task<WebCart?> OpenAsync(PreppaDbContext db, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await db.WebCarts.AsNoTracking().FirstOrDefaultAsync(row => row.Token == token && row.ExpiresAt > now, cancellationToken) is not { } cart)
        {
            return null;
        }

        if (cart.OpenedAt is null)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var first = await db.WebCarts.Where(row => row.Id == cart.Id && row.OpenedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.OpenedAt, now), cancellationToken);
            if (first > 0)
            {
                await CountAsync(db, cart.CookId, now, StoreCount.CartOpened, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return cart;
    }

    /// <summary>
    /// <see cref="OrderSource.Site"/> when the token is a cart of this menu at the scope's cook. A made-up token does not
    /// stop the order: it only leaves no mark.
    /// </summary>
    internal static async Task<OrderSource?> SourceAsync(PreppaDbContext db, string? token, long menuId, CancellationToken cancellationToken) =>
        !string.IsNullOrEmpty(token) && await db.WebCarts.AnyAsync(row => row.Token == token && row.MenuId == menuId, cancellationToken)
            ? OrderSource.Site
            : null;

    /// <summary>One more on the cook's day (<see cref="CookSiteDay"/>), whoever else is counting.</summary>
    internal static Task CountAsync(PreppaDbContext db, long cookId, DateTimeOffset now, StoreCount what, CancellationToken cancellationToken)
    {
        var date = TashkentTime.Today(now);
        var (visits, carts, opened) = (what == StoreCount.Visit ? 1 : 0, what == StoreCount.Cart ? 1 : 0, what == StoreCount.CartOpened ? 1 : 0);
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO cook_site_days (cook_id, date, visits, carts, carts_opened)
            VALUES ({cookId}, {date}, {visits}, {carts}, {opened})
            ON CONFLICT (cook_id, date) DO UPDATE SET
                visits = cook_site_days.visits + EXCLUDED.visits,
                carts = cook_site_days.carts + EXCLUDED.carts,
                carts_opened = cook_site_days.carts_opened + EXCLUDED.carts_opened
            """, cancellationToken);
    }
}

internal enum StoreCount
{
    Visit,
    Cart,
    CartOpened,
}

/// <summary>
/// Saved carts a minute for one cook's site, all visitors together (<see cref="StoreOptions.CartsPerMinute"/>): whoever
/// changes addresses still cannot fill the table. In memory, as the other limits.
/// </summary>
public sealed class StoreCartLimiter(IOptions<StoreOptions> options) : IDisposable
{
    private readonly PartitionedRateLimiter<long> _limiter = PartitionedRateLimiter.Create<long, long>(cookId =>
        RateLimitPartition.GetFixedWindowLimiter(cookId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.CartsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    public bool TryTake(long cookId)
    {
        using var lease = _limiter.AttemptAcquire(cookId);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
