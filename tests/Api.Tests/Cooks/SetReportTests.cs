using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Infrastructure.Reports;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// Step 17 reports (SPEC "Setlar" → "Hisobot"): a set is one ranked row by its set id (<c>isSet</c>, portions, sum);
/// a dish row counts only what was sold alone (a set's components never add to it); cancelled orders stay out; the
/// rows still add up to the orders' subtotals.
/// </summary>
public sealed class SetReportTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task SetIsOneRankedRow_DishesOnlyAlone_TotalsAddUp()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var sets = await SetWorld.AddLunchSetAsync(Services, world);
        await OrderAsync(fixture, world, "Dilnoza", lines: [(sets.SetRowId, 2), (world.PlovItemId, 1)]);
        await OrderAsync(fixture, world, "Aziz", lines: [(sets.SetRowId, 1), (world.SaladItemId, 1)]);
        var (_, cancelled) = await OrderAsync(fixture, world, "Bekzod", lines: [(sets.SetRowId, 4)]);
        using var cook = CookClient(fixture, world.Cook);
        using (var cancel = await PostAsync(cook, $"/api/cook/orders/{cancelled}/cancel", new { }))
        {
            cancel.EnsureSuccessStatusCode();
        }

        var json = Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        var report = (await cook.GetFromJsonAsync<CookReport>("/api/cook/reports", json, Ct))!;

        Assert.Equal(
            [("Tushlik set", true, (long?)null, (long?)sets.SetId, 3L, 108_000L), ("Plov", false, world.PlovDishId, null, 1L, 30_000L), ("Salat", false, world.SaladDishId, null, 1L, 12_000L)],
            report.Dishes.Select(row => (row.Name, row.IsSet, row.DishId, row.SetId, row.Qty, row.Total)));
        Assert.DoesNotContain(report.Dishes, row => row.Name == "Non"); // the hidden component row is not a dish sold
        Assert.Equal(2L, report.Selected.Orders);
    }
}
