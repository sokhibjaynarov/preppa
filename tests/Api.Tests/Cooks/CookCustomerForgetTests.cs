using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Deadlines;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Receipts;
using Preppa.Api.Tests.Seed;
using Preppa.Domain;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Customers.ForgetApi;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Cooks;

/// <summary>
/// "Mijoz ma'lumotini o'chirish" on the customer's card (SPEC "Boshqa qoidalar"): the cook erases a phone customer, who has
/// no Mini App to do it in. What is erased and what stays is as in <see cref="CustomerForgetTests"/>.
/// </summary>
public sealed class CookCustomerForgetTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task APhoneCustomer_IsErased_AndEverySumStays()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var (profileId, orderId, menuId) = await person.OrderByPhoneYesterdayAsync(Services, world, panel);
        var userId = (await OwnerOfAsync(Services, profileId)).UserId;
        Assert.Superset(
            new HashSet<string> { "users.first_name", "users.phone", "addresses.name", "orders.address_snapshot", "orders.comment", "payments.note" },
            (await PersonalDataScan.FindAsync(Services, person.Values)).Select(place => place.Split(':')[0]).ToHashSet());
        var before = await SumsAsync(Services, world, panel, menuId);

        await EraseAsync(panel, profileId);

        Assert.Equal(before, await SumsAsync(Services, world, panel, menuId));
        Assert.Equal((Nameless, null, true), await NameAsync(profileId));
        Assert.Empty(await PersonalDataScan.FindAsync(
            Services, person.Values, new Dictionary<string, string> { ["outbox_messages"] = $"chat_id = {world.Cook.OwnerTelegramId} AND alert_key IS NULL" }));
        var row = await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(user => user.Id == userId, Ct));
        Assert.Equal(("—", null, true), (row.FirstName, row.Phone, row.DeletedAt is not null));

        // The order's history says what and how much, and no longer whom to.
        var order = (await CustomerApi.GetAsync<MenuOrdersResponse>(Services, panel, $"/api/cook/menus/{menuId}/orders")).Orders.Single(line => line.Id == orderId);
        Assert.Equal((Nameless, null, "—", null, false), (order.CustomerName, order.CustomerPhone, order.AddressName, order.Comment, order.CanChange));
        var stop = Assert.Single((await CustomerApi.GetAsync<MenuSummaryResponse>(Services, panel, $"/api/cook/menus/{menuId}/summary")).Addresses);
        Assert.Equal(("—", null, null, Nameless, null), (stop.Name, stop.AddressText, stop.Lat, stop.ContactName, stop.ContactPhone));

        // The bot's lists have no empty label for what is gone: the stop is a title, the customer and nothing else.
        await using var scope = Services.CreateAsyncScope();
        var delivery = (await scope.ServiceProvider.GetRequiredService<DeadlineSummary>().RenderAsync(menuId, world.Cook.CookId, Language.Uz, Ct))[^1];
        Assert.Equal(["1. O'chirilgan mijoz (—): 1 ta buyurtma", "Mijoz: O'chirilgan mijoz"], delivery.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)[1..]);

        var audited = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(entry => entry.CookId == world.Cook.CookId && entry.Action == "customer.forgotten", Ct));
        Assert.Equal(
            (AuditActorType.Cook, world.Cook.OwnerUserId, "cook_customer", profileId.ToString(CultureInfo.InvariantCulture), null, null),
            (audited.ActorType, audited.ActorUserId, audited.Entity, audited.EntityId, audited.Before, audited.After));
    }

    /// <summary>They are a name on old orders: in no list, found by nothing, and nobody to write for.</summary>
    [Fact]
    public async Task AnErasedCustomer_IsNoLongerOneOfTheCooks()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var profileId = (await person.OrderByPhoneYesterdayAsync(Services, world, panel)).ProfileId;
        var other = await AddAsync(panel, "Bahrom aka", ApiSeed.NextPhone());
        var addressId = await WithDbAsync(Services, db => db.Addresses.IgnoreQueryFilters([TenantFilter.Name])
            .Where(address => address.CookCustomerId == profileId).Select(address => address.Id).SingleAsync(Ct));
        Assert.Equal(2, (await ListAsync(panel, "")).Count);

        await EraseAsync(panel, profileId);

        foreach (var query in new[] { "", "?sort=debt", "?query=" + Uri.EscapeDataString("mijoz") })
        {
            Assert.DoesNotContain(await ListAsync(panel, query), customer => customer.Id == profileId);
        }

        Assert.Equal([other], (await ListAsync(panel, "")).Select(customer => customer.Id));
        foreach (var path in new[] { "", "/debt" })
        {
            using var card = await panel.GetAsync($"/api/cook/customers/{profileId}{path}", Ct);
            await HttpAssert.StatusAsync(card, HttpStatusCode.NotFound);
        }

        Assert.Empty(await CustomerApi.GetAsync<List<object>>(Services, panel, $"/api/cook/customers/{profileId}/addresses"));
        using var added = await panel.PostAsJsonAsync($"/api/cook/customers/{profileId}/addresses", person.Address(), Ct);
        await CustomerApi.AssertProblemAsync(added, HttpStatusCode.NotFound, "customer_not_found");
        using var edited = await panel.PutAsJsonAsync($"/api/cook/customers/{profileId}/addresses/{addressId}", person.Address(), Ct);
        await CustomerApi.AssertProblemAsync(edited, HttpStatusCode.NotFound, "customer_not_found");
        using var paid = await panel.PostAsJsonAsync(
            $"/api/cook/customers/{profileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 1_000, method = "cash" }, Ct);
        await HttpAssert.StatusAsync(paid, HttpStatusCode.NotFound);

        // The same person, added again: somebody new, with nothing of before.
        var again = await AddAsync(panel, person.TypedName, person.Phone);
        Assert.NotEqual(profileId, again);
        Assert.Equal(0, (await CustomerApi.GetAsync<CustomerDebtDetail>(Services, panel, $"/api/cook/customers/{again}/debt")).OrderCount);
    }

    /// <summary>An amount written now would be owed by nobody.</summary>
    [Fact]
    public async Task TheirOrders_AreOnlyHistory()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var (profileId, delivered, _) = await person.OrderByPhoneYesterdayAsync(Services, world, panel);
        var cancelled = await PlacedAsync(panel, world, profileId);
        await ForgetPerson.OkAsync(panel.PostAsJsonAsync($"/api/cook/orders/{cancelled}/cancel", new { }, Ct));
        await EraseAsync(panel, profileId);

        using var placed = await PlaceAsync(panel, world, profileId);
        await CustomerApi.AssertProblemAsync(placed, HttpStatusCode.Conflict, "customer_forgotten");
        foreach (var orderId in new[] { delivered, cancelled })
        {
            using var changed = await panel.PutAsJsonAsync($"/api/cook/orders/{orderId}", OrderBody(world, profileId), Ct);
            await CustomerApi.AssertProblemAsync(changed, HttpStatusCode.Conflict, "customer_forgotten");
            using var refused = await panel.PostAsJsonAsync($"/api/cook/orders/{orderId}/cancel", new { }, Ct);
            await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "customer_forgotten");
        }

        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId));
    }

    [Fact]
    public async Task ACustomerWithTelegram_DoesItThemselves()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var (client, userId, profileId) = await person.EnterAsync(fixture, world.Cook);

        using var refused = await ForgetAsync(panel, profileId);

        await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "customer_has_telegram");
        Assert.Equal((userId, person.Name, person.Phone, false), await OwnerOfAsync(Services, profileId));
        client.Dispose();
    }

    [Fact]
    public async Task AnOrderOnItsWay_RefusesIt()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var (profileId, _, _) = await person.OrderByPhoneYesterdayAsync(Services, world, panel);
        await PlacedAsync(panel, world, profileId);

        using var refused = await ForgetAsync(panel, profileId);

        var blocked = await BlockedAsync(Services, refused);
        var cook = await CookNameAsync(Services, world);
        Assert.Equal([cook], blocked.Cooks);
        Assert.Equal([new Blocker(cook, "order", Date: TashkentTime.Today(DateTimeOffset.UtcNow))], blocked.Blockers);
        Assert.Equal((person.TypedName, person.Phone, false), await NameAsync(profileId));
        Assert.Equal(0, await TimesAuditedAsync(Services, profileId));
    }

    [Fact]
    public async Task ASecondRequest_ErasesNothingMore()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var profileId = await AddAsync(panel, person.TypedName, person.Phone);
        await EraseAsync(panel, profileId);
        var nameless = await OwnerOfAsync(Services, profileId);

        await EraseAsync(panel, profileId);

        Assert.Equal(nameless, await OwnerOfAsync(Services, profileId));
        Assert.Equal(1, await TimesAuditedAsync(Services, profileId));
        using var unknown = await ForgetAsync(panel, long.MaxValue);
        await HttpAssert.StatusAsync(unknown, HttpStatusCode.NotFound);
    }

    /// <summary>The erasure stands at the customer's addresses; another device of the cook's still has their card open.</summary>
    [Fact]
    public async Task WhatTheCookWritesWhileTheDataIsErased_LandsOnNobody()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var (profileId, _, _) = await person.OrderByPhoneYesterdayAsync(Services, world, panel);
        var addressId = await WithDbAsync(Services, db => db.Addresses.IgnoreQueryFilters([TenantFilter.Name])
            .Where(address => address.CookCustomerId == profileId).Select(address => address.Id).SingleAsync(Ct));

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM addresses WHERE id = {addressId} FOR UPDATE", Ct));
        var erasing = ForgetAsync(panel, profileId);
        await held.WaitUntilBlockingAsync(erasing);
        var placing = PlaceAsync(panel, world, profileId);
        var adding = panel.PostAsJsonAsync($"/api/cook/customers/{profileId}/addresses", person.Address("Dacha"), Ct);
        var editing = panel.PutAsJsonAsync($"/api/cook/customers/{profileId}/addresses/{addressId}", person.Address("Hovli"), Ct);
        await held.WaitUntilAllWaitAsync(erasing, placing, adding, editing);
        await held.CommitAsync();

        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        using var placed = await placing;
        await CustomerApi.AssertProblemAsync(placed, HttpStatusCode.Conflict, "customer_forgotten");
        using var added = await adding;
        await CustomerApi.AssertProblemAsync(added, HttpStatusCode.NotFound, "customer_not_found");
        using var edited = await editing;
        await CustomerApi.AssertProblemAsync(edited, HttpStatusCode.NotFound, "customer_not_found");
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId));
        Assert.Empty(await PersonalDataScan.FindAsync(
            Services, person.Values, new Dictionary<string, string> { ["outbox_messages"] = $"chat_id = {world.Cook.OwnerTelegramId} AND alert_key IS NULL" }));
    }

    /// <summary>They are verifying their phone in the Mini App at that moment: by the time it is the cook's turn they have Telegram.</summary>
    [Fact]
    public async Task ACustomerWhoComesToTelegramAtThatMoment_IsLeftToThemselves()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var profileId = await AddAsync(panel, person.TypedName, person.Phone);
        var (client, userId) = await person.SignInAsync(fixture, world.Cook);
        await ForgetPerson.OkAsync(client.PostAsync("/api/customer/phone", null, Ct));

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM cook_customers WHERE id = {profileId} FOR UPDATE", Ct));
        var contact = person.ContactAsync(fixture, world.Cook);
        await held.WaitUntilBlockingAsync(contact);
        var erasing = ForgetAsync(panel, profileId);
        await held.WaitUntilAllWaitAsync(contact, erasing);
        await held.CommitAsync();

        await ForgetPerson.OkAsync(contact);
        using var refused = await erasing;
        await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "customer_has_telegram");
        Assert.Equal((userId, person.Name, person.Phone, false), await OwnerOfAsync(Services, profileId));
        client.Dispose();
    }

    private static Task<HttpResponseMessage> ForgetAsync(HttpClient panel, long profileId) =>
        panel.PostAsJsonAsync($"/api/cook/customers/{profileId}/forget", new { }, Ct);

    private static async Task EraseAsync(HttpClient panel, long profileId)
    {
        using var response = await ForgetAsync(panel, profileId);
        await HttpAssert.StatusAsync(response, HttpStatusCode.NoContent);
    }

    private async Task<(string Name, string? Phone, bool IsDeleted)> NameAsync(long profileId)
    {
        var (_, name, phone, isDeleted) = await OwnerOfAsync(Services, profileId);
        return (name, phone, isDeleted);
    }

    private Task<List<CookCustomerListItem>> ListAsync(HttpClient panel, string query) =>
        CustomerApi.GetAsync<List<CookCustomerListItem>>(Services, panel, "/api/cook/customers" + query);

    private async Task<long> AddAsync(HttpClient panel, string name, string phone)
    {
        using var added = await panel.PostAsJsonAsync("/api/cook/customers", new { name, phone }, Ct);
        return (await CustomerApi.ReadAsync<CookCustomerResponse>(Services, added)).Id;
    }

    /// <summary>A phone order of today's menu to a shared address.</summary>
    private static object OrderBody(CustomerWorld world, long profileId) => new
    {
        clientRequestId = Guid.NewGuid(),
        cookCustomerId = profileId,
        addressId = world.AddressId,
        items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } },
        paymentMethod = "cash",
    };

    private static Task<HttpResponseMessage> PlaceAsync(HttpClient panel, CustomerWorld world, long profileId) =>
        panel.PostAsJsonAsync($"/api/cook/menus/{world.MenuId}/orders", OrderBody(world, profileId), Ct);

    private async Task<long> PlacedAsync(HttpClient panel, CustomerWorld world, long profileId)
    {
        using var placed = await PlaceAsync(panel, world, profileId);
        return (await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, placed)).Order.Id;
    }
}
