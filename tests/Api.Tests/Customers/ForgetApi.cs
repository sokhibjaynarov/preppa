using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Cooks;
using Preppa.Api.Tests.Receipts;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Persistence.Views;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>The forget endpoints as the Mini App calls and reads them, and what must be the same before and after.</summary>
internal static class ForgetApi
{
    public const string Url = "/api/customer/forget";

    /// <summary>What an Uzbek cook sees afterwards.</summary>
    public const string Nameless = "O'chirilgan mijoz";

    internal sealed record Blocker(string Cook, string Kind, long? Amount = null, DateOnly? Date = null);

    internal sealed record State(List<string> Cooks, List<Blocker> Blockers);

    public static Task<State> StateAsync(IServiceProvider services, HttpClient client) => CustomerApi.GetAsync<State>(services, client, Url);

    public static Task<HttpResponseMessage> PostAsync(HttpClient client) => client.PostAsJsonAsync(Url, new { }, Ct);

    public static async Task EraseAsync(HttpClient client)
    {
        using var response = await PostAsync(client);
        await HttpAssert.StatusAsync(response, HttpStatusCode.NoContent);
    }

    /// <summary>The list of a 409 <c>forget_blocked</c>.</summary>
    public static async Task<State> BlockedAsync(IServiceProvider services, HttpResponseMessage response)
    {
        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "forget_blocked");
        return (await response.Content.ReadFromJsonAsync<State>(CustomerApi.Json(services), Ct))!;
    }

    public static Task<string> CookNameAsync(IServiceProvider services, CustomerWorld world) => WithDbAsync(
        services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == world.Cook.CookId).Select(cook => cook.DisplayName).SingleAsync(Ct));

    /// <summary>The name, phone and <c>deleted_at</c> of the user a profile belongs to now.</summary>
    public static async Task<(long UserId, string Name, string? Phone, bool IsDeleted)> OwnerOfAsync(IServiceProvider services, long profileId)
    {
        var user = await WithDbAsync(services, db => db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(profile => profile.Id == profileId).Select(profile => profile.User).SingleAsync(Ct));
        return (user.Id, user.FirstName, user.Phone, user.DeletedAt is not null);
    }

    /// <summary>How many times a profile's data was erased.</summary>
    public static Task<int> TimesAuditedAsync(IServiceProvider services, long profileId) => WithDbAsync(
        services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(
            (AuditLogEntry row) => row.Action == "customer.forgotten" && row.EntityId == profileId.ToString(), Ct));

    /// <summary>Everything that is counted at the cook's: their reports, the orders' money, the ledger and the platform's statistics.</summary>
    public static async Task<string> SumsAsync(
        IServiceProvider services, CustomerWorld world, HttpClient panel, params long[] otherMenus)
    {
        var parts = new List<string>();
        foreach (var granularity in new[] { "day", "week", "month" })
        {
            using var report = await panel.GetAsync($"/api/cook/reports?granularity={granularity}", Ct);
            await ForgetPerson.OkAsync(report);
            parts.Add(await report.Content.ReadAsStringAsync(Ct));
        }

        foreach (var menuId in otherMenus.Append(world.MenuId))
        {
            var menu = await CustomerApi.GetAsync<MenuOrdersResponse>(services, panel, $"/api/cook/menus/{menuId}/orders");
            parts.AddRange(menu.Orders.Select(order => string.Create(CultureInfo.InvariantCulture,
                $"{order.Id} {order.Status} {order.Subtotal} {order.DeliveryFee} {order.Discount} {order.Total} {order.Paid} {order.PaidStatus} {order.PaymentMethod} {order.Fulfillment} {string.Join(',', order.Items.Select(item => $"{item.Name}×{item.Qty}={item.LineTotal}"))}")));
            parts.AddRange(menu.Dishes.Select(dish => $"{dish.Name} {dish.Qty}"));
        }

        parts.Add(await WithDbAsync(services, async db =>
        {
            await CookDailyStatsView.RefreshAsync(db, Ct);
            var days = await db.CookDailyStats.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(day => day.CookId == world.Cook.CookId).OrderBy(day => day.Date).ToListAsync(Ct);
            var ledger = await db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(entry => entry.CookId == world.Cook.CookId).OrderBy(entry => entry.Id)
                .Select(entry => new { entry.Id, entry.CookCustomerId, entry.Type, entry.Amount, entry.OrderId, entry.PaymentId, entry.CreatedAt }).ToListAsync(Ct);
            var payments = await db.Payments.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(payment => payment.CookId == world.Cook.CookId).OrderBy(payment => payment.Id)
                .Select(payment => new { payment.Id, payment.CookCustomerId, payment.Amount, payment.Method, payment.Status, payment.OrderId, payment.CreatedAt }).ToListAsync(Ct);
            return JsonSerializer.Serialize(new { days, ledger, payments });
        }));
        return string.Join('\n', parts);
    }
}
