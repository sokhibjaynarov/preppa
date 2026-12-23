using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Analytics;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;
using Ct2 = Preppa.Api.Tests.Billing.BillingSeed;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// TrialAndDueChecks (SPEC "Background job'lar": "Sinov tugashiga 3 kun qolganda eslatma; to'lov muddatidan 7 kun
/// o'tsa past_due; 30 kun faolsiz bo'lsa churned"; plan decisions 6–8, 12): each check runs twice and still acts once.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class TrialAndDueChecksTests(ApiPostgresFixture fixture)
{
    /// <summary>2026-12-10 09:00 Tashkent: the job's run.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);

    private IServiceProvider Services => fixture.Services;

    private TrialAndDueChecks Checks => Services.GetRequiredService<TrialAndDueChecks>();

    private static CancellationToken Ct => Ct2.Ct;

    private async Task RunTwiceAsync(DateTimeOffset now, params long[] cookIds)
    {
        await Checks.RunOnceAsync(now, cookIds, Ct);
        await Checks.RunOnceAsync(now, cookIds, Ct);
    }

    private async Task<List<string>> OwnerMessagesAsync(SeededAdmin owner, string cookName) =>
        [.. (await PlatformMessagesAsync(fixture, owner.TelegramId)).Where(text => text.Contains(cookName, StringComparison.Ordinal))];

    [Fact]
    public async Task TrialEnding_OncePerEndDate_AgainAfterExtension_NotFourDaysAhead_NotForActive()
    {
        var soon = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now.AddDays(2), createdAt: Now.AddDays(-5));
        var far = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now.AddDays(4), createdAt: Now.AddDays(-5));
        var active = await CookAsync(Services, CookStatus.Active, trialEndsAt: Now.AddDays(2), createdAt: Now.AddDays(-5));
        var russian = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now, createdAt: Now.AddDays(-5), language: Language.Ru);

        await RunTwiceAsync(Now, soon.CookId, far.CookId, active.CookId, russian.CookId);

        Assert.Equal(
            "Preppa: sinov davringiz 12.12.2026 kuni tugaydi. Undan keyin oylik to'lov boshlanadi.",
            Assert.Single(await PlatformMessagesAsync(fixture, soon.OwnerTelegramId)));
        Assert.Empty(await PlatformMessagesAsync(fixture, far.OwnerTelegramId));
        Assert.Empty(await PlatformMessagesAsync(fixture, active.OwnerTelegramId));
        Assert.Contains("заканчивается 10.12.2026", Assert.Single(await PlatformMessagesAsync(fixture, russian.OwnerTelegramId)));

        // The next day: the same end date, nothing new. Extended by the owner: one more for the new date.
        await RunTwiceAsync(Now.AddDays(1), soon.CookId);
        Assert.Single(await PlatformMessagesAsync(fixture, soon.OwnerTelegramId));
        await SetAsync(soon.CookId, trialEndsAt: Now.AddDays(3));
        await RunTwiceAsync(Now.AddDays(1), soon.CookId);
        var messages = await PlatformMessagesAsync(fixture, soon.OwnerTelegramId);
        Assert.Equal(2, messages.Count);
        Assert.Contains("13.12.2026", messages[1]);
    }

    [Fact]
    public async Task TrialEnded_OwnerHearsOnce_StatusUnchanged()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var name = "Sinov " + Guid.NewGuid().ToString("N")[..8];
        var cook = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now.AddDays(-1), createdAt: Now.AddDays(-15), lastActiveAt: Now, name: name);

        await RunTwiceAsync(Now, cook.CookId);
        await RunTwiceAsync(Now.AddDays(1), cook.CookId);

        Assert.Equal($"{name}: sinov davri 09.12.2026 kuni tugadi.", Assert.Single(await OwnerMessagesAsync(owner, name)));
        Assert.Equal(CookStatus.Trial, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task PastDue_SevenDaysAfterDue_OnceWithAuditAndMessages_NotBefore_NotSuspendedOrChurned()
    {
        await CardAsync(Services);
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var name = "Kechikkan " + Guid.NewGuid().ToString("N")[..8];
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: Now, name: name);
        var almost = await CookAsync(Services, CookStatus.Trial, lastActiveAt: Now);
        var suspended = await CookAsync(Services, CookStatus.Suspended, lastActiveAt: Now);
        var due = Now.AddDays(-7);
        var invoice = await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), due, amount: 153_000);
        await InvoiceAsync(Services, almost.CookId, new DateOnly(2026, 11, 1), due.AddHours(1));
        await InvoiceAsync(Services, suspended.CookId, new DateOnly(2026, 11, 1), due.AddDays(-20));

        await RunTwiceAsync(Now, cook.CookId, almost.CookId, suspended.CookId);

        Assert.Equal(CookStatus.PastDue, (await LoadCookAsync(Services, cook.CookId)).Status);
        Assert.Equal(CookStatus.Trial, (await LoadCookAsync(Services, almost.CookId)).Status);
        Assert.Equal(CookStatus.Suspended, (await LoadCookAsync(Services, suspended.CookId)).Status);

        var audit = Assert.Single(await StatusAuditsAsync(cook.CookId));
        Assert.Equal(AuditActorType.System, audit.ActorType);
        Assert.Null(audit.ActorUserId);
        Assert.Contains("\"past_due\"", audit.After);
        Assert.Contains("\"active\"", audit.Before);

        // The past_due message stands for this week's "muddati o'tdi": one message, not two.
        Assert.Equal(
            "Preppa: 01.11.2026 – 30.11.2026 uchun 153 000 so'm hali to'lanmagan, hisobingiz \"to'lov kechikkan\" holatiga o'tdi. "
            + "Ishlashda davom etasiz.\n\nTo'lov uchun karta: " + Card + " (Preppa)" + AppsLine,
            Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)));
        Assert.Equal(
            $"{name} \"to'lov kechikkan\" holatiga o'tdi: 01.11.2026 – 30.11.2026 uchun 153 000 so'm.",
            Assert.Single(await OwnerMessagesAsync(owner, name)));
        Assert.Empty(await PlatformMessagesAsync(fixture, suspended.OwnerTelegramId));

        // An hour later the trial cook's invoice is 7 days past due as well.
        await RunTwiceAsync(Now.AddHours(1), almost.CookId);
        Assert.Equal(CookStatus.PastDue, (await LoadCookAsync(Services, almost.CookId)).Status);
        Assert.NotNull(invoice);
    }

    [Fact]
    public async Task Overdue_OnTheDueDayThenWeekly_StopsWhenPaidOrCancelled()
    {
        await CardAsync(Services);
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var name = "Muddat " + Guid.NewGuid().ToString("N")[..8];
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: Now.AddDays(14), name: name);
        var paidName = "Tolagan " + Guid.NewGuid().ToString("N")[..8];
        var paid = await CookAsync(Services, CookStatus.Active, lastActiveAt: Now.AddDays(14), name: paidName);
        var due = Now.AddHours(-1);
        await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), due, amount: 153_000);
        await InvoiceAsync(Services, paid.CookId, new DateOnly(2026, 11, 1), due, status: InvoiceStatus.Paid);
        var cancelled = await InvoiceAsync(Services, paid.CookId, new DateOnly(2026, 10, 1), due);
        await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cancelled.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, InvoiceStatus.Cancelled), Ct));

        // Before the due time: nothing.
        await RunTwiceAsync(due.AddMinutes(-1), cook.CookId, paid.CookId);
        Assert.Empty(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));

        await RunTwiceAsync(Now, cook.CookId, paid.CookId);
        Assert.Equal(
            "Preppa: 01.11.2026 – 30.11.2026 uchun 153 000 so'm to'lov muddati (10.12.2026) o'tdi. Iltimos, to'lovni amalga oshiring."
            + "\n\nTo'lov uchun karta: " + Card + " (Preppa)" + AppsLine,
            Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)));
        Assert.Equal(
            $"{name}: 01.11.2026 – 30.11.2026 uchun 153 000 so'm to'lov muddati (10.12.2026) o'tdi.",
            Assert.Single(await OwnerMessagesAsync(owner, name)));

        // Days 1–5 nothing new; on day 7 the cook is past_due (its message stands for the week); day 14 one more.
        await RunTwiceAsync(Now.AddDays(3), cook.CookId);
        Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));
        await RunTwiceAsync(Now.AddDays(7), cook.CookId);
        Assert.Equal(2, (await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)).Count);
        await RunTwiceAsync(Now.AddDays(14), cook.CookId);
        var messages = await PlatformMessagesAsync(fixture, cook.OwnerTelegramId);
        Assert.Equal(3, messages.Count);
        Assert.Contains("to'lov muddati (10.12.2026) o'tdi", messages[2]);
        Assert.Equal(3, (await OwnerMessagesAsync(owner, name)).Count);

        Assert.Empty(await PlatformMessagesAsync(fixture, paid.OwnerTelegramId));
        Assert.Empty(await OwnerMessagesAsync(owner, paidName));
    }

    [Fact]
    public async Task Churned_ThirtyDaysInactive_Once_FromLastActivityMenuOrSignUp_NotSuspended()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var name = "Ketgan " + Guid.NewGuid().ToString("N")[..8];
        var gone = await CookAsync(Services, CookStatus.PastDue, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-30), name: name);
        var almost = await CookAsync(Services, CookStatus.Active, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-29));
        var published = await CookAsync(Services, CookStatus.Active, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-40));
        var newcomer = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now.AddDays(10), createdAt: Now.AddDays(-20));
        var silentNewcomer = await CookAsync(Services, CookStatus.Trial, trialEndsAt: Now.AddDays(10), createdAt: Now.AddDays(-31));
        var suspended = await CookAsync(Services, CookStatus.Suspended, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-60));
        await WithDbAsync(Services, db =>
        {
            db.Events.Add(new AnalyticsEvent { CookId = published.CookId, Type = EventType.MenuPublished, CreatedAt = Now.AddDays(-2) });
            return db.SaveChangesAsync(Ct);
        });

        long[] ids = [gone.CookId, almost.CookId, published.CookId, newcomer.CookId, silentNewcomer.CookId, suspended.CookId];
        await RunTwiceAsync(Now, ids);

        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, gone.CookId)).Status);
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, almost.CookId)).Status);
        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, published.CookId)).Status);
        Assert.Equal(CookStatus.Trial, (await LoadCookAsync(Services, newcomer.CookId)).Status);
        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, silentNewcomer.CookId)).Status);
        Assert.Equal(CookStatus.Suspended, (await LoadCookAsync(Services, suspended.CookId)).Status);

        var audit = Assert.Single(await StatusAuditsAsync(gone.CookId));
        Assert.Contains("\"past_due\"", audit.Before);
        Assert.Contains("\"churned\"", audit.After);
        Assert.Equal($"{name} 30 kundan beri faol emas: holati \"yopilgan\" (churned).", Assert.Single(await OwnerMessagesAsync(owner, name)));

        // Churned is left alone afterwards (the owner brings a returning cook back by hand).
        await RunTwiceAsync(Now.AddDays(40), gone.CookId);
        Assert.Single(await StatusAuditsAsync(gone.CookId));
    }

    /// <summary>
    /// An owner brings a cook back by hand. The cook gets the 30 days from that decision, not from an activity of long ago;
    /// "oxirgi faollik" on the owner's screens stays the cook's own.
    /// </summary>
    [Theory]
    [InlineData(CookStatus.Churned, "active")]
    [InlineData(CookStatus.Suspended, "trial")]
    [InlineData(CookStatus.Suspended, null)] // "Blokdan chiqarish"
    public async Task Churned_BroughtBackByAnOwner_HasThirtyDaysFromThen(CookStatus was, string? edited)
    {
        var now = DateTimeOffset.UtcNow; // audit_log is stamped by the database
        var lastActive = now.AddDays(-45);
        var cook = await CookAsync(Services, was, createdAt: now.AddDays(-90), lastActiveAt: lastActive);
        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        using var changed = edited is null
            ? await owner.PostAsJsonAsync($"/api/admin/cooks/{cook.CookId}/unblock", new { reason = "Kelishdik" }, Ct)
            : await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = edited }, Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var back = await LoadCookAsync(Services, cook.CookId);
        Assert.Equal(edited == "trial" ? CookStatus.Trial : CookStatus.Active, back.Status);

        await RunTwiceAsync(now.AddDays(1), cook.CookId);
        await RunTwiceAsync(now.AddDays(29), cook.CookId);

        var kept = await LoadCookAsync(Services, cook.CookId);
        Assert.Equal(back.Status, kept.Status);
        Assert.Equal(lastActive, kept.LastActiveAt!.Value, TimeSpan.FromSeconds(1));

        // Nothing from them for 30 days: gone again.
        await RunTwiceAsync(now.AddDays(31), cook.CookId);
        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    /// <summary>Only bringing a cook back counts: an owner's note, or trial → active, says nothing about a silent cook.</summary>
    [Fact]
    public async Task Churned_AnotherEditOfTheOwner_DoesNotBeginTheThirtyDaysAnew()
    {
        var now = DateTimeOffset.UtcNow;
        var cook = await CookAsync(Services, CookStatus.Trial, trialEndsAt: now.AddDays(5), createdAt: now.AddDays(-90), lastActiveAt: now.AddDays(-45));
        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        using var changed = await owner.PutAsJsonAsync($"/api/admin/cooks/{cook.CookId}", new { status = "active", notes = "Qo'ng'iroq qildim" }, Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        await RunTwiceAsync(now.AddDays(1), cook.CookId);

        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, cook.CookId)).Status);
    }

    [Fact]
    public async Task OneCookFails_TheOthersAreChecked_TheRunFails_AndTheNextRunCatchesUp()
    {
        var name = "Xatoli " + Guid.NewGuid().ToString("N")[..8];
        var broken = await CookAsync(Services, CookStatus.Active, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-45), name: name);
        var good = await CookAsync(Services, CookStatus.Active, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-45));
        long[] ids = [broken.CookId, good.CookId];

        await using (await RefusedInserts.IntoAsync(Services, "audit_log", $"NEW.cook_id = {broken.CookId}"))
        {
            var failure = await Assert.ThrowsAsync<CookChecksFailedException>(() => Checks.RunOnceAsync(Now, ids, Ct));

            Assert.Contains(broken.CookId.ToString(CultureInfo.InvariantCulture), failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(good.CookId.ToString(CultureInfo.InvariantCulture), failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(name, failure.Message, StringComparison.Ordinal); // Hangfire keeps this text and Sentry gets it
        }

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, broken.CookId)).Status);
        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, good.CookId)).Status);

        await Checks.RunOnceAsync(Now.AddDays(1), ids, Ct);

        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, broken.CookId)).Status);
        Assert.Single(await StatusAuditsAsync(good.CookId));
    }

    [Fact]
    public async Task PastDueAndChurnedTheSameDay_BothRecordedInOrder()
    {
        var cook = await CookAsync(Services, CookStatus.Active, createdAt: Now.AddDays(-90), lastActiveAt: Now.AddDays(-45));
        await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-20));

        await RunTwiceAsync(Now, cook.CookId);

        Assert.Equal(CookStatus.Churned, (await LoadCookAsync(Services, cook.CookId)).Status);
        var audits = await StatusAuditsAsync(cook.CookId);
        Assert.Equal(2, audits.Count);
        Assert.Contains("\"past_due\"", audits[0].After);
        Assert.Contains("\"churned\"", audits[1].After);
    }

    [Fact]
    public async Task OwnerSuspendedFirst_JobDoesNotOverwrite_OtherCooksStillChecked()
    {
        var cook = await CookAsync(Services, CookStatus.Active, lastActiveAt: Now);
        await InvoiceAsync(Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(-10));
        await SetAsync(cook.CookId, status: CookStatus.Suspended);
        var next = await CookAsync(Services, CookStatus.Active, lastActiveAt: Now);
        await InvoiceAsync(Services, next.CookId, new DateOnly(2026, 11, 1), Now.AddDays(-10));

        await Checks.RunOnceAsync(Now, [cook.CookId, next.CookId], Ct);

        Assert.Equal(CookStatus.Suspended, (await LoadCookAsync(Services, cook.CookId)).Status);
        Assert.Empty(await StatusAuditsAsync(cook.CookId));
        Assert.Equal(CookStatus.PastDue, (await LoadCookAsync(Services, next.CookId)).Status);
    }

    private Task<int> SetAsync(long cookId, DateTimeOffset? trialEndsAt = null, CookStatus? status = null) =>
        WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cookId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.TrialEndsAt, row => trialEndsAt ?? row.TrialEndsAt)
                .SetProperty(row => row.Status, row => status ?? row.Status), Ct));

    private Task<List<AuditLogEntry>> StatusAuditsAsync(long cookId) =>
        WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == cookId && entry.Action == "cook.status_auto").OrderBy(entry => entry.Id).ToListAsync(Ct));

    [Fact]
    public async Task Review_TheDueDateShownToTheCook_IsNotCalledPassedOnThatSameDay()
    {
        // Review finding: the invoice says "To'lov muddati: 08.12.2026", so the cook may pay all of 8 December;
        // "muddati o'tdi" (and the dashboard's overdue) must start on 9 December, not at 03:00 on the 8th.
        await CardAsync(Services);
        await DueDaysAsync(Services, null);
        var plan = await PlanAsync(Services, monthlyPrice: 150_000, perOrderPrice: 0);
        var cook = await CookAsync(Services, CookStatus.Active, plan, lastActiveAt: new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        await Services.GetRequiredService<InvoiceGenerator>().RunAsync(FirstOfDecember, [cook.CookId], Ct);
        var invoice = Assert.Single(await InvoicesAsync(Services, cook.CookId));
        Assert.Contains("To'lov muddati: 08.12.2026.", Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId)));

        // 8 December, 23:59 Tashkent: still in time.
        Assert.False(BillingRules.IsOverdue(invoice.DueAt, new DateTimeOffset(2026, 12, 8, 18, 59, 0, TimeSpan.Zero)));
        await RunTwiceAsync(new DateTimeOffset(2026, 12, 8, 4, 0, 0, TimeSpan.Zero), cook.CookId);
        Assert.Single(await PlatformMessagesAsync(fixture, cook.OwnerTelegramId));

        // 9 December, 09:00 Tashkent: overdue.
        await RunTwiceAsync(new DateTimeOffset(2026, 12, 9, 4, 0, 0, TimeSpan.Zero), cook.CookId);
        var messages = await PlatformMessagesAsync(fixture, cook.OwnerTelegramId);
        Assert.Equal(2, messages.Count);
        Assert.Contains("to'lov muddati (08.12.2026) o'tdi", messages[1]);
    }
}
