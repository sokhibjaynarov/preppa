using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Billing;
using Oshpazim.Domain;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Menus;
using Oshpazim.Api.Tests.Owner;
using Oshpazim.Api.Tests.Seed;
using static Oshpazim.Api.Tests.Billing.BillingSeed;
using static Oshpazim.Api.Tests.Owner.OwnerlessSeed;
using Ct2 = Oshpazim.Api.Tests.Billing.BillingSeed;

namespace Oshpazim.Api.Tests.Billing;

/// <summary>
/// Cook handover PR1 (spec §4, §7): a cook with no owner is not billed and its trial does not run: no invoice even
/// with a plan, the daily checks neither end a trial nor churn it (its trial starts when it is handed over), and a
/// broadcast to the cooks does not reach it (there is no one to reach).
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class OwnerlessCookBillingTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => Ct2.Ct;

    [Fact]
    public async Task OwnerlessCook_WithAPlanAndOrders_GetsNoInvoice()
    {
        await CardAsync(Services);
        var plan = await StatsSeed.PlanAsync(Services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var cook = await CookAsync(Services, CookStatus.Active, plan);
        await StatsSeed.MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 3), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await MakeOwnerlessAsync(Services, cook.CookId);

        var created = await Services.GetRequiredService<InvoiceGenerator>().RunAsync(FirstOfDecember, [cook.CookId], Ct);

        Assert.Empty(created);
        Assert.Empty(await InvoicesAsync(Services, cook.CookId));
    }

    /// <summary>"Oshpaz topshirib olindi" at <paramref name="at"/>: the day the current owner took the cook.</summary>
    private Task AcceptedAtAsync(SeededCook cook, DateTimeOffset at) =>
        StatsSeed.WithDbAsync(Services, async db =>
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Cook,
                ActorUserId = cook.OwnerUserId,
                CookId = cook.CookId,
                Action = "cook.handover_accepted",
                Entity = "cook",
                EntityId = cook.CookId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CreatedAt = at.ToUniversalTime(),
            });
            await db.SaveChangesAsync(Ct);
        });

    [Fact]
    public async Task HandedOverCook_IsBilledOnlyForOrdersFromTheDayItsOwnerTookIt()
    {
        await CardAsync(Services);
        var plan = await StatsSeed.PlanAsync(Services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var cook = await CookAsync(Services, CookStatus.Active, plan);
        await StatsSeed.MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 3), MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000));
        await StatsSeed.MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 20), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await AcceptedAtAsync(cook, new DateTimeOffset(2026, 11, 15, 9, 0, 0, TashkentTime.Offset));

        var created = await Services.GetRequiredService<InvoiceGenerator>().RunAsync(FirstOfDecember, [cook.CookId], Ct);

        Assert.Single(created);
        var invoice = Assert.Single(await InvoicesAsync(Services, cook.CookId));
        Assert.Equal(1, invoice.OrderCount);
        Assert.Equal(151_000, invoice.Amount);
    }

    [Fact]
    public async Task HandedOverCook_TakenAfterThePeriod_GetsNoInvoiceForIt()
    {
        await CardAsync(Services);
        var plan = await StatsSeed.PlanAsync(Services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var cook = await CookAsync(Services, CookStatus.Active, plan);
        await StatsSeed.MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 20), MenuStatus.Closed, new SeedOrder("IT Park", 30_000));
        await AcceptedAtAsync(cook, FirstOfDecember.AddHours(1)); // 1 December, 04:00 in Tashkent

        var created = await Services.GetRequiredService<InvoiceGenerator>().RunAsync(FirstOfDecember.AddDays(5), [cook.CookId], Ct);

        Assert.Empty(created);
        Assert.Empty(await InvoicesAsync(Services, cook.CookId));
    }

    [Fact]
    public async Task OwnerlessCook_LongPastItsTrial_AndIdle_IsNotMovedByTheDailyChecks()
    {
        var cook = await CookAsync(Services, CookStatus.Trial, trialEndsAt: null, createdAt: FirstOfDecember.AddDays(-90));
        await StatsSeed.WithDbAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"UPDATE cooks SET trial_ends_at = NULL WHERE id = {cook.CookId}", Ct));
        await MakeOwnerlessAsync(Services, cook.CookId);

        await Services.GetRequiredService<TrialAndDueChecks>().RunOnceAsync(FirstOfDecember, [cook.CookId], Ct);

        Assert.Equal(CookStatus.Trial, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task OwnerlessCook_IsNoBroadcastRecipient()
    {
        var owned = await CookAsync(Services, CookStatus.Trial);
        var ownerless = await CookAsync(Services, CookStatus.Trial);
        await MakeOwnerlessAsync(Services, ownerless.CookId);
        var scope = Services.GetRequiredService<BroadcastRecipientScope>();
        scope.OnlyCookIds = [owned.CookId, ownerless.CookId];
        try
        {
            await using var services = Services.CreateAsyncScope();
            var recipients = await services.ServiceProvider.GetRequiredService<Broadcasts>().RecipientsAsync(BroadcastAudience.All, Ct);

            Assert.Equal([owned.CookId], recipients.Select(recipient => recipient.CookId));
        }
        finally
        {
            scope.OnlyCookIds = null;
        }
    }
}
