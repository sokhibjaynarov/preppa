using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Infrastructure.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// Step 7 helpers over <see cref="CustomerApi.SeedWorldAsync"/> (a cook with an open menu of today, IT Park address,
/// plov 30 000 and salad 12 000): customers order through the customer API, the test moves the deadline into the past
/// and runs the job itself for its own cook only (the shared host runs no Hangfire).
/// </summary>
internal static class DeadlineWorld
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The cook's own Mini App session (cook role).</summary>
    public static HttpClient CookClient(ApiPostgresFixture fixture, SeededCook cook) =>
        fixture.CreateClient(fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Cook]).Token);

    /// <summary>A Telegram customer of the world who orders through the customer API; returns the order id.</summary>
    public static async Task<(SeededCustomer Customer, long OrderId)> OrderAsync(
        ApiPostgresFixture fixture,
        CustomerWorld world,
        string name,
        string payment = "cash",
        string? comment = null,
        bool canMessage = false,
        params (long Item, int Qty)[] lines)
    {
        var customer = await CustomerApi.CustomerAsync(fixture.Services, world, firstName: name, canMessage: canMessage);
        using var client = fixture.CreateClient(customer.Token);
        using var response = await CustomerApi.PlaceAsync(
            client, world.MenuId, CustomerApi.OrderBody(paymentMethod: payment, comment: comment, lines: lines.Length > 0 ? lines : [(world.PlovItemId, 1)]));
        var placed = await CustomerApi.ReadAsync<CustomerPlacedOrderResponse>(fixture.Services, response);
        return (customer, placed.Order.Id);
    }

    public static async Task PassDeadlineAsync(IServiceProvider services, long menuId)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
    }

    public static async Task SetDeadlineAsync(IServiceProvider services, long menuId, DateTimeOffset deadline)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, deadline), Ct);
    }

    /// <summary>One CloseDeadlines run, for this cook's menus only.</summary>
    public static Task<IReadOnlyList<CloseAttempt>> CloseAsync(IServiceProvider services, long cookId) =>
        services.GetRequiredService<CloseDeadlinesJob>().RunOnceAsync([cookId], Ct);

    /// <summary>Passes the deadline and runs the job; the menu must close.</summary>
    public static async Task CloseMenuAsync(IServiceProvider services, CustomerWorld world)
    {
        await PassDeadlineAsync(services, world.MenuId);
        var attempt = Assert.Single(await CloseAsync(services, world.Cook.CookId));
        Assert.Null(attempt.Error);
    }

    /// <summary>Every platform bot message the cook received, once the outbox is drained for the cook's chat.</summary>
    /// <summary>The cook's messages from their own bot (seeded with <c>cook_chat_access</c>: the direct path).</summary>
    public static async Task<List<string>> CookMessagesAsync(ApiPostgresFixture fixture, SeededCook cook) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, cook.OwnerTelegramId))
            .Select(call => call.Field("text") ?? "")];

    public static async Task<long> RuleAsync(IServiceProvider services, long cookId, BonusType type, int threshold, string? value = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var rule = new BonusRule { CookId = cookId, Type = type, Threshold = threshold, Value = value };
        db.BonusRules.Add(rule);
        await db.SaveChangesAsync(Ct);
        return rule.Id;
    }

    public static async Task<T> WithDbAsync<T>(IServiceProvider services, Func<OshpazimDbContext, Task<T>> read)
    {
        await using var scope = services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }

    public static string Today(CustomerWorld world, IServiceProvider services) =>
        WithDbAsync(services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
                .Where(menu => menu.Id == world.MenuId).Select(menu => menu.Date).SingleAsync(Ct))
            .GetAwaiter().GetResult().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        await client.PostAsJsonAsync(path, body, Ct);
}
