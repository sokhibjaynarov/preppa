using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Customers;
using Oshpazim.Domain.Bonuses;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>"Bugungi menyu" for the customer (SPEC "Mijoz Mini App'i" 1).</summary>
public sealed class CustomerMenuTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Menu_ShowsDishesPortionsLeft_AndTheBonusProgressOfTheCustomersOwnAddressOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: 5);
        await RuleAsync(world, BonusType.FreeDelivery, threshold: 10);
        var colleague = await CustomerApi.CustomerAsync(Services, world);
        var viewer = await CustomerApi.CustomerAsync(Services, world);
        await MoveAddressAsync(colleague, world.AddressId);
        using (var colleagueClient = fixture.CreateClient(colleague.Token))
        using (var placed = await CustomerApi.PlaceAsync(colleagueClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 3)])))
        {
            Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        }

        var bankCustomer = await CustomerApi.CustomerAsync(Services, world);
        await MoveAddressAsync(bankCustomer, world.OtherGroupAddressId);
        using (var bankClient = fixture.CreateClient(bankCustomer.Token))
        using (var placed = await CustomerApi.PlaceAsync(bankClient, world.MenuId, CustomerApi.OrderBody(lines: [(world.SaladItemId, 1)])))
        {
            Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        }

        using var client = fixture.CreateClient(viewer.Token);
        using var response = await client.GetAsync($"/api/customer/menus/{world.MenuId}", Ct);
        var json = await response.Content.ReadAsStringAsync(Ct);
        var menu = await CustomerApi.ReadAsync<CustomerMenuResponse>(Services, response);

        Assert.True(menu.AcceptingOrders);
        Assert.Null(menu.MyOrderId);
        var plov = menu.Items.Single(item => item.Id == world.PlovItemId);
        Assert.Equal(("Plov", "guruch, go'sht, sabzi", 30_000L, (int?)2, false), (plov.Name, plov.Description, plov.Price, plov.Remaining, plov.SoldOut));
        Assert.Null(menu.Items.Single(item => item.Id == world.SaladItemId).Remaining);
        var progress = menu.Progress!;
        Assert.Equal((world.AddressId, "IT Park", "3-qavat", 1), (progress.AddressId, progress.Name, progress.FloorNote, progress.Orders));
        var bonus = Assert.Single(progress.Bonuses);
        Assert.Equal((BonusType.FreeDelivery, 10, 9, false), (bonus.Type, bonus.Threshold, bonus.Remaining, bonus.Reached));
        Assert.DoesNotContain("Bank Markaziy", json);
    }

    [Fact]
    public async Task SoldOutMark_ShowsTugadi()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenuItems.IgnoreQueryFilters()
                .Where(item => item.Id == world.PlovItemId).ExecuteUpdateAsync(set => set.SetProperty(item => item.SoldOut, true), Ct);
        }

        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(Services, client, $"/api/customer/menus/{world.MenuId}");
        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        Assert.True(menu.Items.Single(item => item.Id == world.PlovItemId).SoldOut);
        await CustomerApi.AssertProblemAsync(order, HttpStatusCode.Conflict, "sold_out");
    }

    [Theory]
    [InlineData(MenuStatus.Draft)]
    [InlineData(MenuStatus.Scheduled)]
    [InlineData(MenuStatus.Cancelled)]
    public async Task UnpublishedMenu_IsNotFound(MenuStatus status)
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetStatusAsync(world.MenuId, status);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var byId = await client.GetAsync($"/api/customer/menus/{world.MenuId}", Ct);
        using var today = await client.GetAsync("/api/customer/menus/today", Ct);

        Assert.Equal(HttpStatusCode.NotFound, byId.StatusCode);
        await CustomerApi.AssertProblemAsync(today, HttpStatusCode.NotFound, "no_menu_today");
    }

    [Fact]
    public async Task ClosedMenu_IsReadOnly()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        await SetStatusAsync(world.MenuId, MenuStatus.Closed);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var menu = await CustomerApi.GetAsync<CustomerMenuResponse>(Services, client, "/api/customer/menus/today");
        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));

        Assert.Equal((world.MenuId, false), (menu.Id, menu.AcceptingOrders));
        await CustomerApi.AssertProblemAsync(order, HttpStatusCode.Conflict, "menu_not_open");
    }

    [Fact]
    public async Task AnotherCooksMenu_IsNotFound()
    {
        var mine = await CustomerApi.SeedWorldAsync(Services);
        var theirs = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, mine);
        using var client = fixture.CreateClient(customer.Token);

        using var menu = await client.GetAsync($"/api/customer/menus/{theirs.MenuId}", Ct);
        using var order = await CustomerApi.PlaceAsync(client, theirs.MenuId, CustomerApi.OrderBody(lines: [(theirs.PlovItemId, 1)]));

        Assert.Equal(HttpStatusCode.NotFound, menu.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, order.StatusCode);
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, theirs.PlovItemId));
    }

    private async Task RuleAsync(CustomerWorld world, BonusType type, int threshold)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        db.BonusRules.Add(new BonusRule { CookId = world.Cook.CookId, Type = type, Threshold = threshold });
        await db.SaveChangesAsync(Ct);
    }

    private async Task MoveAddressAsync(SeededCustomer customer, long addressId)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookCustomers.IgnoreQueryFilters()
            .Where(profile => profile.Id == customer.ProfileId).ExecuteUpdateAsync(set => set.SetProperty(profile => profile.DefaultAddressId, addressId), Ct);
    }

    private async Task SetStatusAsync(long menuId, MenuStatus status)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().DailyMenus.IgnoreQueryFilters()
            .Where(menu => menu.Id == menuId).ExecuteUpdateAsync(set => set.SetProperty(menu => menu.Status, status), Ct);
    }
}
