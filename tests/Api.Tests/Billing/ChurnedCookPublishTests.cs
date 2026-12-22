using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Seed;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// A <c>churned</c> cook who works again is billed by nothing (invoices and the daily checks skip the status, and only an
/// owner changes it): when such a cook's menu goes out, the owners hear of it, at most once a week per cook.
/// </summary>
public sealed class ChurnedCookPublishTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    private Task<int> StatusAsync(long cookId, CookStatus status, string name) =>
        WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == cookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.Status, status).SetProperty(cook => cook.DisplayName, name), Ct));

    private static async Task<MenuResponse> PublishAsync(CookApi api, DateOnly date, DateTimeOffset? publishAt = null)
    {
        var dish = await MenuEndpointsTests.DishAsync(api, "Plov " + date.Day, 30_000);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBody(date, (dish.Id, 30_000, null)));
        return await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = Array.Empty<long>(), publishAt });
    }

    private async Task<List<string>> AlertsAsync(SeededAdmin owner, string cookName) =>
        [.. (await PlatformMessagesAsync(fixture, owner.TelegramId)).Where(text => text.Contains(cookName, StringComparison.Ordinal))];

    private static string Name(string first) => first + " " + Guid.NewGuid().ToString("N")[..6];

    [Fact]
    public async Task AChurnedCookPublishes_TheOwnersHearOnceAWeek_AndTheStatusStays()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        using var api = await CookApi.CreateAsync(fixture);
        var name = Name("Qaytgan Karima");
        await StatusAsync(api.Cook.CookId, CookStatus.Churned, name);

        await PublishAsync(api, Tomorrow);
        // Scheduled for later is a publish too.
        await PublishAsync(api, Tomorrow.AddDays(1), TashkentTime.At(Tomorrow.AddDays(1), new TimeOnly(8, 0)));

        Assert.Equal(
            $"{name} \"ketgan\" holatida, lekin menyu e'lon qildi. Bu holatda unga hisob-faktura chiqmaydi: qaytgan bo'lsa, oshpaz kartasida holatini \"Faol\" qiling.",
            Assert.Single(await AlertsAsync(owner, name)));

        // A week later nobody has changed the status yet, and the cook still publishes.
        var key = $"churned-cook-active:{api.Cook.CookId}";
        Assert.Equal(1, await WithDbAsync(Services, db => db.AlertThrottles.Where(row => row.Key == key)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.SentAt, row => row.SentAt.AddDays(-7)), Ct)));
        await PublishAsync(api, Tomorrow.AddDays(2));

        Assert.Equal(2, (await AlertsAsync(owner, name)).Count);
        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, api.Cook.CookId)).Status);
    }

    [Fact]
    public async Task AWorkingCookPublishes_NobodyIsTold()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        using var api = await CookApi.CreateAsync(fixture);
        var name = Name("Faol Feruza");
        await StatusAsync(api.Cook.CookId, CookStatus.PastDue, name);

        await PublishAsync(api, Tomorrow);

        Assert.Empty(await AlertsAsync(owner, name));
    }

    /// <summary>Scheduled far ahead while the cook was active; it opens by itself after the cook became churned.</summary>
    [Fact]
    public async Task AMenuScheduledBeforeTheCookChurned_Opens_TheOwnersHear()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        using var api = await CookApi.CreateAsync(fixture);
        var name = Name("Rejali Ra'no");
        await StatusAsync(api.Cook.CookId, CookStatus.Active, name);
        var menu = await PublishAsync(api, Tomorrow, TashkentTime.At(Tomorrow, new TimeOnly(8, 0)));
        Assert.Equal(MenuStatus.Scheduled, menu.Status);
        await StatusAsync(api.Cook.CookId, CookStatus.Churned, name);

        await WithDbAsync(Services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == menu.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.PublishAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct));
        await using (var scope = Services.CreateAsyncScope())
        {
            // The host's own publisher may be first: then this waits for it and finds the menu open.
            await scope.ServiceProvider.GetRequiredService<MenuPostSender>().OpenScheduledAsync(menu.Id, Ct);
        }

        Assert.Equal(MenuStatus.Open, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Status);
        Assert.Single(await AlertsAsync(owner, name));
    }
}
