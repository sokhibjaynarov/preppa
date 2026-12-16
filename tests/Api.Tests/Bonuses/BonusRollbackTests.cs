using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Tests.Customers;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// A rollback runs the previous release on the BonusItems schema (CLAUDE.md "Migrations are backward compatible"). That
/// release replaces order lines and deletes draft menu rows without knowing the bonus links, so the links must go with
/// their parent row instead of blocking the delete.
/// </summary>
public sealed class BonusRollbackTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task DeletingAMenuRowOrOrderLine_TheWayThePreviousReleaseDoes_TakesItsBonusLinksAlong()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var cookId = world.Cook.CookId;
        var non = await SeedBonusAsync(Services, cookId, "Non");
        await LinkAsync(Services, cookId, world.PlovItemId, non);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);
        using var placed = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(null, lines: [(world.PlovItemId, 1)]));
        Assert.True(placed.IsSuccessStatusCode, await placed.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1, await CountAsync(Services, $"SELECT count(*)::int AS \"Value\" FROM order_item_bonuses WHERE cook_id = {cookId}"));

        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            // OrderService.ChangeAsync of the previous release removes the old lines; CookMenuRows deletes menu rows.
            await db.Database.ExecuteSqlAsync($"DELETE FROM order_items WHERE cook_id = {cookId}", Ct);
            await db.Database.ExecuteSqlAsync($"DELETE FROM daily_menu_items WHERE id = {world.PlovItemId} AND cook_id = {cookId}", Ct);
        }

        Assert.Equal(0, await CountAsync(Services, $"SELECT count(*)::int AS \"Value\" FROM order_item_bonuses WHERE cook_id = {cookId}"));
        Assert.Equal(0, await CountAsync(Services, $"SELECT count(*)::int AS \"Value\" FROM menu_item_bonuses WHERE cook_id = {cookId}"));
    }
}
