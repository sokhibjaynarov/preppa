using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Courier;
using Preppa.Api.Tests.Receipts;
using Preppa.Domain;
using Preppa.Domain.Menus;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Customers.ForgetApi;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// What a customer has to settle before their data goes (SPEC "Boshqa qoidalar"): an order that is still to come, an unpaid
/// amount, and money the cook has not looked at yet. The question lists it by cook, the 409 repeats it, and nothing is
/// erased meanwhile, at no cook.
/// </summary>
public sealed class CustomerForgetBlockerTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static DateOnly Today => TashkentTime.Today(DateTimeOffset.UtcNow);

    [Fact]
    public async Task AnOrder_UntilItIsDelivered_ThenWhatIsUnpaid()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var cook = await CookNameAsync(Services, world);
        var (customer, _) = await OrderAsync(fixture, world, "Kutgan");
        using var client = fixture.CreateClient(customer.Token);
        using var panel = CookClient(fixture, world.Cook);

        // Before the close nothing is charged, so the order alone says that there is something to pay.
        await AssertBlockedAsync(client, customer.ProfileId!.Value, new Blocker(cook, "order", Date: Today));

        await CloseMenuAsync(Services, world);
        await AssertBlockedAsync(client, customer.ProfileId.Value, new Blocker(cook, "order", Date: Today), new Blocker(cook, "unpaid", 35_000));

        await ForgetPerson.DeliverAsync(Services, world.MenuId);
        await AssertBlockedAsync(client, customer.ProfileId.Value, new Blocker(cook, "unpaid", 35_000));

        await PayAsync(panel, customer.ProfileId.Value, 30_000);
        await AssertBlockedAsync(client, customer.ProfileId.Value, new Blocker(cook, "unpaid", 5_000));

        await PayAsync(panel, customer.ProfileId.Value, 5_000);
        Assert.Empty((await StateAsync(Services, client)).Blockers);
        await EraseAsync(client);
    }

    [Fact]
    public async Task ACancelledOrder_DoesNot()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (customer, orderId) = await OrderAsync(fixture, world, "Bekor");
        using var client = fixture.CreateClient(customer.Token);
        await ForgetPerson.OkAsync(client.PostAsJsonAsync($"/api/customer/orders/{orderId}/cancel", new { }, Ct));

        Assert.Empty((await StateAsync(Services, client)).Blockers);
        await EraseAsync(client);
    }

    /// <summary>A cook who never marks deliveries must not keep somebody's data for ever.</summary>
    [Fact]
    public async Task AnOrderOfAnEarlierDay_NobodyMarkedDelivered_DoesNot()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var panel = CookClient(fixture, world.Cook);
        var byPhone = await person.OrderByPhoneYesterdayAsync(Services, world, panel);
        await WithDbAsync(Services, async db =>
        {
            await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.Id == byPhone.OrderId)
                .ExecuteUpdateAsync(set => set.SetProperty(order => order.Status, OrderStatus.Preparing).SetProperty(order => order.DeliveredAt, (DateTimeOffset?)null), Ct);
            return await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == byPhone.MenuId)
                .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, MenuStatus.Closed), Ct);
        });
        var (client, _, _) = await person.EnterAsync(fixture, world.Cook);

        Assert.Empty((await StateAsync(Services, client)).Blockers);
        await EraseAsync(client);
        client.Dispose();
    }

    /// <summary>What the courier already took is not asked for again; the rest is.</summary>
    [Fact]
    public async Task CashTheCookHasNotConfirmed()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var cook = await CookNameAsync(Services, world.World);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using (var courier = CourierWorld.Client(fixture, token))
        {
            await ForgetPerson.OkAsync(courier.PostAsJsonAsync(
                "/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 20_000, clientRequestId = Guid.NewGuid() }, Ct));
        }

        await ForgetPerson.DeliverAsync(Services, world.World.MenuId);
        using var client = fixture.CreateClient(world.Dilnoza.Token);

        await AssertBlockedAsync(
            client, world.Dilnoza.ProfileId!.Value, new Blocker(cook, "unpaid", 15_000), new Blocker(cook, "courier_cash", 20_000));
    }

    /// <summary>The order is paid as far as the customer can tell: only the cook's answer is missing.</summary>
    [Fact]
    public async Task AReceiptTheCookHasNotAnswered()
    {
        using var world = await ReceiptWorld.CreateAsync(fixture);
        var cook = await CookNameAsync(Services, world.World);
        var profileId = world.Customer.ProfileId!.Value;
        var receipt = await world.UploadOkAsync();
        await world.CloseNowAsync();
        await ForgetPerson.DeliverAsync(Services, world.World.MenuId);

        await AssertBlockedAsync(world.CustomerClient, profileId, new Blocker(cook, "receipt", Date: Today));

        using var confirmed = await world.ConfirmAsync(receipt.Id);
        await ForgetPerson.OkAsync(confirmed);
        await EraseAsync(world.CustomerClient);
    }

    /// <summary>All or nothing: what is open at one cook keeps the data at the other too.</summary>
    [Fact]
    public async Task OneCooksOrder_KeepsTheDataAtEveryCook()
    {
        var person = ForgetPerson.New();
        var settled = await CustomerApi.SeedWorldAsync(Services);
        var open = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, settledProfile) = await person.EnterAsync(fixture, settled.Cook);
        var (other, _, openProfile) = await person.EnterAsync(fixture, open.Cook);
        await person.OrderHomeAsync(Services, open, other);
        other.Dispose();

        var state = await AssertBlockedAsync(client, settledProfile, new Blocker(await CookNameAsync(Services, open), "order", Date: Today));

        Assert.Equal(2, state.Cooks.Count);
        Assert.Equal((person.Name, person.Phone), ((await OwnerOfAsync(Services, openProfile)).Name, (await OwnerOfAsync(Services, openProfile)).Phone));
        client.Dispose();
    }

    private static Task PayAsync(HttpClient panel, long profileId, long amount) => ForgetPerson.OkAsync(panel.PostAsJsonAsync(
        $"/api/cook/customers/{profileId}/payments", new { clientRequestId = Guid.NewGuid(), amount, method = "cash" }, Ct));

    /// <summary>The question shows exactly this, the request is refused with the same, and the profile is still somebody's.</summary>
    private async Task<State> AssertBlockedAsync(HttpClient client, long profileId, params Blocker[] expected)
    {
        var asked = await StateAsync(Services, client);
        Assert.Equal(expected, asked.Blockers);

        using var refused = await PostAsync(client);
        var answer = await BlockedAsync(Services, refused);
        Assert.Equal(asked.Cooks, answer.Cooks);
        Assert.Equal(expected, answer.Blockers);
        Assert.False((await OwnerOfAsync(Services, profileId)).IsDeleted);
        Assert.Equal(0, await TimesAuditedAsync(Services, profileId));
        return answer;
    }
}
