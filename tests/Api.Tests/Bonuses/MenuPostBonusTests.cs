using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using static Preppa.Api.Tests.Bonuses.BonusTestKit;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>
/// The group menu post (SPEC "Har bir taomga bonus" §1.18, items 36–37): every row with the same bonuses — one
/// "Har bir porsiyaga: …" line under the title, never cut; otherwise a "  + …" line under each row with bonuses, dropped
/// first (with the "↳" lines) when the text is over the limit.
/// </summary>
public sealed class MenuPostBonusTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<RenderedMenuPost> RenderAsync(CustomerWorld world, int maxLength = MenuPostRenderer.MaxText)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MenuPostRenderer>().RenderAsync(world.MenuId, world.GroupId, Ct, maxLength);
    }

    [Fact]
    public async Task SameBonusesOnEveryRow_OneLineUnderTheTitle()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        var qahva = await SeedBonusAsync(Services, world.Cook.CookId, "Qahva");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non, qahva);
        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, non, qahva);

        var post = await RenderAsync(world);

        Assert.Contains("menyusi\nHar bir porsiyaga: Non, Qahva\n\n• Plov — 30 000 so'm\n• Salat — 12 000 so'm\n\nBuyurtma:", post.Text);
        Assert.DoesNotContain("  + ", post.Text);
    }

    [Fact]
    public async Task DifferentBonuses_ALineUnderEachRowWithBonuses()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non);

        var post = await RenderAsync(world);

        Assert.Contains("• Plov — 30 000 so'm\n  + Non\n• Salat — 12 000 so'm\n\nBuyurtma:", post.Text);
        Assert.DoesNotContain("Har bir porsiyaga", post.Text);
    }

    [Fact]
    public async Task OverTheLimit_BonusLinesGoFirst_TheCommonLineStays()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        var salat = await SeedBonusAsync(Services, world.Cook.CookId, "Salat");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non, salat);
        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, non);
        var full = await RenderAsync(world);

        var cut = await RenderAsync(world, full.Text.Length - 1);

        Assert.DoesNotContain("  + ", cut.Text);
        Assert.Contains("• Plov — 30 000 so'm\n• Salat — 12 000 so'm\n\nBuyurtma:", cut.Text);

        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, salat);
        var common = await RenderAsync(world);
        var tight = await RenderAsync(world, common.Text.Length - 1);
        Assert.Contains("Har bir porsiyaga: Non, Salat", tight.Text);
        Assert.Contains("…", tight.Text);
    }

    [Fact]
    public async Task Russian_CommonLine()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var non = await SeedBonusAsync(Services, world.Cook.CookId, "Non");
        await LinkAsync(Services, world.Cook.CookId, world.PlovItemId, non);
        await LinkAsync(Services, world.Cook.CookId, world.SaladItemId, non);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().TgGroups.IgnoreQueryFilters()
                .Where(group => group.Id == world.GroupId).ExecuteUpdateAsync(set => set.SetProperty(group => group.Language, Language.Ru), Ct);
        }

        var post = await RenderAsync(world);

        Assert.Contains("К каждой порции: Non", post.Text);
    }
}
