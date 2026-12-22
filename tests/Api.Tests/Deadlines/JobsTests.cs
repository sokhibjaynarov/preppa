using System.Reflection;
using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Deadlines;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Delivery;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Deadlines;

/// <summary>The Hangfire schedule and CleanupExpiredLinks.</summary>
[Collection(HangfireGlobalState.Name)]
public sealed class JobsTests(ApiPostgresFixture fixture)
{
    // ---- Acceptance "1 daqiqa ichida": CloseDeadlines and DeadlineReminders run every minute ----

    [Fact]
    public async Task RecurringJobs_AreRegistered()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Jobs:Enabled"] = "true", ["Jobs:RunServer"] = "false" });
        _ = factory.Services; // starts the host: the registrar runs

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();
        var jobs = connection.GetRecurringJobs().ToDictionary(job => job.Id, job => job.Cron);

        Assert.Equal(Cron.Minutely(), jobs[CloseDeadlinesJob.Id]);
        Assert.Equal(Cron.Minutely(), jobs[DeadlineRemindersJob.Id]);
        Assert.Equal(RecurringJobsRegistrar.CleanupCron, jobs[CleanupExpiredLinksJob.Id]);
        Assert.DoesNotContain("debt-reminders", jobs.Keys); // credit is gone (2026-12-07): no weekly debt reminder

        // Step 8: the nightly report checks its time every minute; the stats view and webhook health every 5 minutes.
        Assert.Equal(Cron.Minutely(), jobs[Preppa.Api.Owner.NightlyOwnerReportJob.Id]);
        Assert.Equal("*/5 * * * *", jobs[Preppa.Api.Owner.RefreshStatsViewJob.Id]);
        Assert.Equal("*/5 * * * *", jobs[Preppa.Api.Owner.WebhookHealthCheckJob.Id]);
        Assert.Equal("0 22 * * *", jobs[Preppa.Api.Billing.GenerateInvoicesJob.Id]); // step 11: daily 03:00 Tashkent
        Assert.Equal("0 4 * * *", jobs[Preppa.Api.Billing.TrialAndDueChecksJob.Id]); // step 11: daily 09:00 Tashkent
        Assert.Equal("30 23 * * *", jobs[PurgeExpiredReceiptsJob.Id]); // step 16: daily 04:30 Tashkent
        Assert.Equal("*/10 * * * *", jobs[ReceiptDeletionsJob.Id]); // step 16: the R2 delete queue
        Assert.Equal("*/10 * * * *", jobs[Preppa.Api.Receipts.ReceiptStoreCheckJob.Id]); // the receipts bucket's probe
        Assert.Equal("*/10 * * * *", jobs[Preppa.Api.Billing.Online.WlcmReconcileJob.Id]); // step 19c: open WLCM orders
        Assert.Equal("30 22 * * *", jobs[Preppa.Api.Backups.NightlyBackupJob.Id]); // Production deploy: daily 03:30 Tashkent
        Assert.Equal("*/5 * * * *", jobs[Preppa.Api.Monitoring.ResourceCheckJob.Id]); // Production deploy: RAM, disk, stale backup
        Assert.Equal(TimeSpan.FromSeconds(5), Jobs.SchedulePollingInterval);
    }

    /// <summary>A job an older release registered stays in Hangfire's storage: the start removes it (credit is gone).</summary>
    [Fact]
    public async Task Start_RemovesTheDebtReminderAnOlderReleaseRegistered()
    {
        var settings = new Dictionary<string, string?> { ["Jobs:Enabled"] = "true", ["Jobs:RunServer"] = "false" };
        await using (var older = new ApiFactory(fixture.ConnectionString, settings))
        {
            older.Services.GetRequiredService<IRecurringJobManager>()
                .AddOrUpdate<CleanupExpiredLinksJob>("debt-reminders", job => job.RunAsync(CancellationToken.None), Cron.Weekly());
            using var storage = older.Services.GetRequiredService<JobStorage>().GetConnection();
            Assert.Contains(storage.GetRecurringJobs(), job => job.Id == "debt-reminders");
        }

        await using var factory = new ApiFactory(fixture.ConnectionString, settings);
        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();

        var ids = connection.GetRecurringJobs().Select(job => job.Id).ToList();
        Assert.DoesNotContain("debt-reminders", ids);
        Assert.Contains(CloseDeadlinesJob.Id, ids);
    }


    /// <summary>
    /// A job that runs long stays one run: it keeps itself hidden from the other workers while it works, and its
    /// <c>DisableConcurrentExecution</c> lock outlives the longest wait for one (a waiter deletes an expired lock).
    /// </summary>
    [Fact]
    public void StorageOptions_AJobThatRunsLong_IsNotStartedBesideItself()
    {
        var options = Jobs.StorageOptions();
        var lockWaits = typeof(Jobs).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<DisableConcurrentExecutionAttribute>())
            .OfType<DisableConcurrentExecutionAttribute>()
            .Select(attribute => TimeSpan.FromSeconds(attribute.TimeoutSec))
            .ToList();

        Assert.True(options.UseSlidingInvisibilityTimeout);
        Assert.Equal(TimeSpan.FromMinutes(5), options.InvisibilityTimeout);
        Assert.Contains(TimeSpan.FromMinutes(30), lockWaits); // the scan works: the nightly backup is found
        Assert.All(lockWaits, wait => Assert.True(wait < options.DistributedLockTimeout, $"{wait} is not below {options.DistributedLockTimeout}"));
    }

    // ---- Acceptance: CleanupExpiredLinks revokes a courier link's token and never deletes the link ----

    [Fact]
    public async Task CleanupExpiredLinks_RevokesCourierTokenKeepsLinkAndCash_DeletesOnlyUnusedExpiredInvites()
    {
        var services = fixture.Services;
        var world = await CustomerApi.SeedWorldAsync(services);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        var now = DateTimeOffset.UtcNow;
        var (linkId, liveLinkId, paymentId, expired, used, live) = await WithDbAsync(services, async db =>
        {
            var link = new CourierLink { CookId = world.Cook.CookId, MenuId = world.MenuId, Token = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddMinutes(-1) };
            var liveLink = new CourierLink { CookId = world.Cook.CookId, MenuId = world.MenuId, Token = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddHours(1) };
            db.CourierLinks.AddRange(link, liveLink);
            var expiredInvite = new Invite { Type = InviteType.Cook, Token = Guid.NewGuid().ToString("N"), CreatedBy = world.Cook.OwnerUserId, ExpiresAt = now.AddMinutes(-1) };
            var usedInvite = new Invite
            {
                Type = InviteType.Cook, Token = Guid.NewGuid().ToString("N"), CreatedBy = world.Cook.OwnerUserId, ExpiresAt = now.AddMinutes(-1),
                UsedBy = customer.UserId, UsedAt = now.AddDays(-1),
            };
            var liveInvite = new Invite { Type = InviteType.Cook, Token = Guid.NewGuid().ToString("N"), CreatedBy = world.Cook.OwnerUserId, ExpiresAt = now.AddHours(1) };
            db.Invites.AddRange(expiredInvite, usedInvite, liveInvite);
            await db.SaveChangesAsync(Ct);
            var payment = new Payment
            {
                CookId = world.Cook.CookId, CookCustomerId = customer.ProfileId!.Value, Amount = 35_000, Method = PaymentMethod.Cash,
                Status = PaymentStatus.Pending, CourierLinkId = link.Id, OrderId = orderId,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(Ct);
            return (link.Id, liveLink.Id, payment.Id, expiredInvite.Id, usedInvite.Id, liveInvite.Id);
        });

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<CleanupExpiredLinksJob>().RunAsync(Ct);
        }

        await WithDbAsync(services, async db =>
        {
            var links = await db.CourierLinks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(row => row.Id == linkId || row.Id == liveLinkId).ToDictionaryAsync(row => row.Id, Ct);
            Assert.Null(links[linkId].Token);
            Assert.NotNull(links[linkId].RevokedAt);
            Assert.NotNull(links[liveLinkId].Token);
            Assert.Null(links[liveLinkId].RevokedAt);
            Assert.Equal(linkId, (await db.Payments.IgnoreQueryFilters([TenantFilter.Name]).SingleAsync(row => row.Id == paymentId, Ct)).CourierLinkId);
            var invites = await db.Invites.Where(row => row.Id == expired || row.Id == used || row.Id == live).Select(row => row.Id).ToListAsync(Ct);
            Assert.Equal(new[] { used, live }.Order(), invites.Order());
            return 0;
        });
    }
    // ---- Step 9: the bot location fallback leaves no stale rows ----

    [Fact]
    public async Task CleanupExpiredLinks_DeletesExpiredLocationRequests_KeepsOpenOnes()
    {
        var services = fixture.Services;
        var world = await CustomerApi.SeedWorldAsync(services);
        var customer = await CustomerApi.CustomerAsync(services, world, canMessage: true);
        var now = DateTimeOffset.UtcNow;
        var (expired, open) = await WithDbAsync(services, async db =>
        {
            var expiredRequest = new LocationRequest
            {
                UserId = customer.UserId, BotId = world.Cook.BotId, ExpiresAt = now.AddMinutes(-1), Lat = 41.3, Lng = 69.2, ReceivedAt = now.AddMinutes(-5),
            };
            var openRequest = new LocationRequest { UserId = world.Cook.OwnerUserId, BotId = world.Cook.BotId, ExpiresAt = now.AddMinutes(5) };
            db.LocationRequests.AddRange(expiredRequest, openRequest);
            await db.SaveChangesAsync(Ct);
            return (expiredRequest.Id, openRequest.Id);
        });

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<CleanupExpiredLinksJob>().RunAsync(Ct);
        }

        var left = await WithDbAsync(services, db => db.LocationRequests.Where(row => row.Id == expired || row.Id == open).Select(row => row.Id).ToListAsync(Ct));
        Assert.Equal([open], left);
    }
}
