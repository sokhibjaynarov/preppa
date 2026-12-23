using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Menus;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Api.Tests.Owner;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;
using Ct2 = Preppa.Api.Tests.Billing.BillingSeed;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// GenerateInvoices (SPEC "Background job'lar": on the 1st at 03:00 Tashkent, unique (cook_id, period_start); acceptance:
/// "ikki marta ishga tushsa, dublikat hisob-faktura yaratilmaydi"): one invoice per billable cook for the previous
/// month, amount = monthly + per-order × the month's orders, sent to the cook through the platform bot with the card.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class GenerateInvoicesTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private InvoiceGenerator Generator => Services.GetRequiredService<InvoiceGenerator>();

    private static CancellationToken Ct => Ct2.Ct;

    [Fact]
    public async Task RunTwiceAndAtOnce_OneInvoicePerCookAndPeriod_OneMessage()
    {
        await CardAsync(Services);
        await DueDaysAsync(Services, null);
        var plan = await PlanAsync(Services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var cook = await CookAsync(Services, CookStatus.Active, plan);
        var other = await CookAsync(Services, CookStatus.Active, plan);
        await MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 3), MenuStatus.Closed,
            new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000), new SeedOrder("IT Park", 30_000, Cancelled: true));
        await MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 30), MenuStatus.Delivered, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, cook.CookId, new DateOnly(2026, 11, 25), MenuStatus.Cancelled, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, cook.CookId, new DateOnly(2026, 10, 31), MenuStatus.Delivered, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, cook.CookId, new DateOnly(2026, 12, 1), MenuStatus.Open, new SeedOrder("IT Park", 30_000));
        await MenuAsync(Services, other.CookId, new DateOnly(2026, 11, 10), MenuStatus.Closed, new SeedOrder("Bank", 30_000));

        await Task.WhenAll(Generator.RunAsync(FirstOfDecember, [cook.CookId, other.CookId], Ct), Generator.RunAsync(FirstOfDecember, [cook.CookId, other.CookId], Ct));
        await Generator.RunAsync(FirstOfDecember.AddHours(1), [cook.CookId, other.CookId], Ct);

        var invoice = Assert.Single(await InvoicesAsync(Services, cook.CookId));
        Assert.Equal(new DateOnly(2026, 11, 1), invoice.PeriodStart);
        Assert.Equal(new DateOnly(2026, 12, 1), invoice.PeriodEnd);
        Assert.Equal((153_000L, 150_000L, 1_000L, 3L, plan), (invoice.Amount, invoice.MonthlyPrice, invoice.PerOrderPrice, invoice.OrderCount, invoice.PlanId!.Value));
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Equal(BillingRules.DueAt(FirstOfDecember, BillingRules.DefaultDueDays), invoice.DueAt);
        Assert.Equal(151_000, Assert.Single(await InvoicesAsync(Services, other.CookId)).Amount);

        var message = Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));
        Assert.Equal(
            "Preppa: 01.11.2026 – 30.11.2026 uchun hisob-faktura.\nOylik to'lov: 150 000 so'm\nBuyurtmalar: 3 × 1 000 so'm\n"
            + "Jami: 153 000 so'm.\nTo'lov muddati: 08.12.2026.\n\nTo'lov uchun karta: " + Card + " (Preppa)" + AppsLine,
            message);

        var audit = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.Entity == "invoice" && entry.CookId == cook.CookId).ToListAsync(Ct));
        var entry = Assert.Single(audit);
        Assert.Equal(("invoice.generate", AuditActorType.System), (entry.Action, entry.ActorType));
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal(153_000, after.RootElement.GetProperty("amount").GetInt64());

        var outbox = await WithDbAsync(Services, db => db.OutboxMessages.Where(row => row.ChatId == cook.OwnerTelegramId).SingleAsync(Ct));
        Assert.Contains("owner.invoice_undelivered", outbox.FailureAlert);
    }

    [Fact]
    public async Task LateRun_FillsOnlyThePreviousMonth_NeverOlderOnes()
    {
        await CardAsync(Services);
        var plan = await PlanAsync(Services, 100_000, 0);
        var cook = await CookAsync(Services, CookStatus.Active, plan);

        // The server was down on 1 December: a run on the 15th still bills November.
        await Generator.RunAsync(new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero), [cook.CookId], Ct);
        // On 3 January only December is billed; a missing month further back is not filled in.
        var other = await CookAsync(Services, CookStatus.Active, plan);
        await Generator.RunAsync(new DateTimeOffset(2027, 1, 3, 4, 0, 0, TimeSpan.Zero), [cook.CookId, other.CookId], Ct);

        Assert.Equal([new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)], (await InvoicesAsync(Services, cook.CookId)).Select(invoice => invoice.PeriodStart));
        Assert.Equal([new DateOnly(2026, 12, 1)], (await InvoicesAsync(Services, other.CookId)).Select(invoice => invoice.PeriodStart));
    }

    [Fact]
    public async Task NotBillable_Skipped_OwnerHearsOfCooksWithoutAPlanOnce()
    {
        await CardAsync(Services);
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var plan = await PlanAsync(Services, 100_000, 1_000);
        var free = await PlanAsync(Services, 0, 0);
        var trialInNovember = await CookAsync(Services, CookStatus.Trial, plan, trialEndsAt: new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero));
        // 31 October 19:30 UTC is 1 November in Tashkent: November is still partly trial.
        var trialOnFirst = await CookAsync(Services, CookStatus.Active, plan, trialEndsAt: new DateTimeOffset(2026, 10, 31, 19, 30, 0, TimeSpan.Zero));
        var suspended = await CookAsync(Services, CookStatus.Suspended, plan);
        var churned = await CookAsync(Services, CookStatus.Churned, plan);
        var zero = await CookAsync(Services, CookStatus.Active, free);
        var noPlan = await CookAsync(Services, CookStatus.Active, name: "Tarifsiz Malika " + Guid.NewGuid().ToString("N")[..4]);
        var newcomer = await CookAsync(Services, CookStatus.Trial, trialEndsAt: new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        long[] ids = [trialInNovember.CookId, trialOnFirst.CookId, suspended.CookId, churned.CookId, zero.CookId, noPlan.CookId, newcomer.CookId];

        await Generator.RunAsync(FirstOfDecember, ids, Ct);
        await Generator.RunAsync(FirstOfDecember.AddHours(2), ids, Ct);

        foreach (var id in ids)
        {
            Assert.Empty(await InvoicesAsync(Services, id));
        }

        var name = (await LoadCookAsync(Services, noPlan.CookId)).DisplayName;
        var alerts = (await PlatformMessagesAsync(fixture, owner.TelegramId)).Where(text => text.Contains(name, StringComparison.Ordinal)).ToList();
        Assert.Equal("01.11.2026 – 30.11.2026: tarifi yo'q oshpazlarga hisob-faktura chiqmadi: " + name, Assert.Single(alerts));
    }

    [Fact]
    public async Task NoCard_TheSupportContactStandsIn_OwnerToldOnce_RussianCookInRussian()
    {
        await CardAsync(Services, set: false);
        await DueDaysAsync(Services, 10);
        try
        {
            var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
            var plan = await PlanAsync(Services, 99_000, 0);
            var cook = await CookAsync(Services, CookStatus.Active, plan, language: Language.Ru);

            await Generator.RunAsync(FirstOfDecember, [cook.CookId], Ct);
            await Generator.RunAsync(FirstOfDecember.AddHours(1), [cook.CookId], Ct);

            Assert.Equal(BillingRules.DueAt(FirstOfDecember, 10), Assert.Single(await InvoicesAsync(Services, cook.CookId)).DueAt);
            var message = Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));
            Assert.StartsWith("Preppa: счёт за 01.11.2026 – 30.11.2026.\nЕжемесячная плата: 99 000 сум\nЗаказы: 0 × 0 сум\nИтого: 99 000 сум.\nСрок оплаты: 11.12.2026.", message);
            Assert.Contains("\n\nРеквизиты для оплаты: @", message);
            Assert.Single(await PlatformMessagesAsync(fixture, owner.TelegramId), text => text.StartsWith("To'lov rekvizitlari kiritilmagan", StringComparison.Ordinal));
        }
        finally
        {
            await CardAsync(Services);
            await DueDaysAsync(Services, null);
        }
    }

    /// <summary>
    /// One cook's invoice cannot be written: the others get theirs, the run ends as failed (Hangfire, the Monitoring
    /// page), the owners hear which cook, at most every 6 hours, and running again makes only the missing invoice.
    /// </summary>
    [Fact]
    public async Task OneCookFails_TheOthersAreBilled_TheRunFails_TheOwnersHearIt_AndTheNextRunFillsIn()
    {
        await CardAsync(Services);
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var plan = await PlanAsync(Services, 100_000, 0);
        var broken = await CookAsync(Services, CookStatus.Active, plan, name: "Xatoli Zuhra " + Guid.NewGuid().ToString("N")[..4]);
        var good = await CookAsync(Services, CookStatus.Active, plan);
        long[] ids = [broken.CookId, good.CookId];
        var name = (await LoadCookAsync(Services, broken.CookId)).DisplayName;

        await using (await RefusedInserts.IntoAsync(Services, "invoices", $"NEW.cook_id = {broken.CookId}"))
        {
            var failure = await Assert.ThrowsAsync<InvoicesFailedException>(() => Generator.RunAsync(FirstOfDecember, ids, Ct));

            Assert.Contains(broken.CookId.ToString(CultureInfo.InvariantCulture), failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(good.CookId.ToString(CultureInfo.InvariantCulture), failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(name, failure.Message, StringComparison.Ordinal); // Hangfire keeps this text and Sentry gets it
            Assert.Single(await InvoicesAsync(Services, good.CookId));
            Assert.Empty(await InvoicesAsync(Services, broken.CookId));

            // Started again by hand: still failed, no second message.
            await Assert.ThrowsAsync<InvoicesFailedException>(() => Generator.RunAsync(FirstOfDecember.AddHours(1), ids, Ct));
        }

        var alerts = (await PlatformMessagesAsync(fixture, owner.TelegramId)).Where(text => text.Contains(name, StringComparison.Ordinal)).ToList();
        Assert.Equal(
            $"01.11.2026 – 30.11.2026: xato tufayli hisob-faktura yaratilmadi: {name}. Ertaga yana uriniladi. Admin panel → Monitoring → generate-invoices.",
            Assert.Single(alerts));

        var created = await Generator.RunAsync(FirstOfDecember.AddDays(1), ids, Ct);

        Assert.Equal([Assert.Single(await InvoicesAsync(Services, broken.CookId)).Id], created);
        Assert.Single(await InvoicesAsync(Services, good.CookId));
        Assert.Single(await PlatformMessagesAsync(fixture, good.OwnerTelegramId));
    }

    [Theory]
    [InlineData(1, "Oshpaz 1")]
    [InlineData(2, "Oshpaz 1, Oshpaz 2")]
    [InlineData(20, "Oshpaz 20")]
    [InlineData(21, "Oshpaz 20 +1")]
    public void FailedNames_NamesTwentyAndCountsTheRest(int cooks, string end)
    {
        var names = InvoiceGenerator.FailedNames([.. Enumerable.Range(1, cooks).Select(number => $"Oshpaz {number}")]);

        Assert.StartsWith("Oshpaz 1", names, StringComparison.Ordinal);
        Assert.EndsWith(end, names, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelledInvoiceOfTheMonth_IsNotMadeAgain()
    {
        await CardAsync(Services);
        var plan = await PlanAsync(Services, 100_000, 0);
        var good = await CookAsync(Services, CookStatus.Active, plan);

        // A cook id that does not exist is not a candidate; a cook whose period is taken by a cancelled invoice gets no
        // new one, and that is not a failure.
        var taken = await CookAsync(Services, CookStatus.Active, plan);
        await InvoiceAsync(Services, taken.CookId, new DateOnly(2026, 11, 1), FirstOfDecember, status: InvoiceStatus.Cancelled);

        await Generator.RunAsync(FirstOfDecember, [taken.CookId, good.CookId, 999_999_999], Ct);

        Assert.Single(await InvoicesAsync(Services, good.CookId));
        Assert.Equal(InvoiceStatus.Cancelled, Assert.Single(await InvoicesAsync(Services, taken.CookId)).Status);
    }
}
