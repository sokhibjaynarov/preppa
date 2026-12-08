using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Receipts;
using Oshpazim.Api.Tests.Deadlines;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Tests.Receipts;

/// <summary>
/// The receipts bucket's check (every 10 minutes): a working bucket passes and leaves no probe object; a failing one, or a
/// delete queue stuck for a day, alerts the owners at most once per interval and fails the run with a cause that names
/// the operation and the error, never a bucket or key. Only this class probes (the <c>_probe/</c> prefix and the
/// <c>receipts:store</c> throttle are its own), and xUnit runs its tests one after another.
/// </summary>
public sealed class ReceiptStoreCheckTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private ReceiptStoreCheckJob Job => Services.GetRequiredService<ReceiptStoreCheckJob>();

    public ValueTask InitializeAsync() => new(ClearThrottleAsync());

    public async ValueTask DisposeAsync()
    {
        fixture.Factory.Receipts.Heal(ReceiptStoreCheckJob.ProbePrefix);
        await ClearThrottleAsync();
    }

    [Fact]
    public async Task WorkingBucket_Passes_AndLeavesNoProbeBehind()
    {
        Assert.Null(await Job.RunOnceAsync([], Ct));

        Assert.DoesNotContain(fixture.Factory.Receipts.Objects.Keys, key => key.StartsWith(ReceiptStoreCheckJob.ProbePrefix, StringComparison.Ordinal));
        Assert.Contains(fixture.Factory.Receipts.Deleted, key => key.StartsWith(ReceiptStoreCheckJob.ProbePrefix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailingBucket_AlertsTheOwnersOnce_AndFailsTheRun()
    {
        var owner = await Seed.ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        try
        {
            fixture.Factory.Receipts.FailPuts(ReceiptStoreCheckJob.ProbePrefix);

            var problem = await Job.RunOnceAsync([owner.TelegramId], Ct);
            Assert.Equal("Put: TimeoutException", problem);
            Assert.Equal(problem, await Job.RunOnceAsync([owner.TelegramId], Ct));

            // One alert in the throttle interval, in the owner's language, with the cause.
            var alerts = await OwnerMessagesAsync(owner.TelegramId);
            var alert = Assert.Single(alerts);
            Assert.Contains("Put: TimeoutException", alert, StringComparison.Ordinal);
            Assert.Contains("R2_RECEIPTS_BUCKET", alert, StringComparison.Ordinal);

            // Hangfire's run fails with the cause, so the Monitoring page shows it.
            var error = await Assert.ThrowsAsync<ReceiptStoreUnhealthyException>(() => Job.RunAsync(Ct));
            Assert.Contains("Put: TimeoutException", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            await RemoveAdminAsync(owner.UserId);
        }
    }

    [Fact]
    public async Task DeleteQueueStuckForADay_IsAProblem()
    {
        var key = $"{ReceiptStoreCheckJob.ProbePrefix}stuck-{Guid.NewGuid():N}";
        await DeadlineWorld.WithDbAsync(Services, async db =>
        {
            db.ReceiptDeletions.Add(new ReceiptDeletion
            {
                ObjectKey = key,
                Attempts = 40,
                // Far ahead: another test's queue run must not take it.
                NextAttemptAt = DateTimeOffset.UtcNow.AddDays(30),
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-2),
            });
            return await db.SaveChangesAsync(Ct);
        });
        try
        {
            var problem = await Job.RunOnceAsync([], Ct);
            Assert.NotNull(problem);
            Assert.StartsWith("Delete: ", problem, StringComparison.Ordinal);
            Assert.Contains("older than a day", problem, StringComparison.Ordinal);
        }
        finally
        {
            await DeadlineWorld.WithDbAsync(Services, db => db.ReceiptDeletions.Where(row => row.ObjectKey == key).ExecuteDeleteAsync(CancellationToken.None));
        }
    }

    private Task<List<string>> OwnerMessagesAsync(long telegramId) =>
        DeadlineWorld.WithDbAsync(Services, async db => (await db.OutboxMessages.AsNoTracking()
                .Where(row => row.ChatId == telegramId && row.Method == "sendMessage").Select(row => row.Payload).ToListAsync(Ct))
            .Select(text => text ?? "").Where(text => text.Contains("R2", StringComparison.Ordinal)).ToList());

    private Task ClearThrottleAsync() =>
        DeadlineWorld.WithDbAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"DELETE FROM alert_throttles WHERE key = {ReceiptStoreCheckJob.ThrottleKey}", CancellationToken.None));

    private Task RemoveAdminAsync(long userId) =>
        DeadlineWorld.WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == userId).ExecuteDeleteAsync(CancellationToken.None));
}
