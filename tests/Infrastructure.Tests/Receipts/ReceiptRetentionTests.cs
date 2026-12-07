using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Receipts;
using Oshpazim.Infrastructure.Tests.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Infrastructure.Tests.Receipts;

/// <summary>
/// Step 16 (SPEC "Karta cheki" → "Maxfiylik va saqlash muddati"): receipts go 90 days after the upload, the row at once and
/// the R2 object through the <c>receipt_deletions</c> queue, retried with a growing wait. Every run is limited to its own
/// cooks, so parallel tests sharing the database do not touch each other's rows.
/// </summary>
public sealed class ReceiptRetentionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryReceiptStore _store = new();

    private ReceiptRetention Retention(OshpazimDbContext db) =>
        new(db, new ReceiptFiles(_store, ReceiptCipherTests.Cipher(ReceiptCipherTests.NewKey(), "1"), new ImageGate()), TimeProvider.System, NullLogger<ReceiptRetention>.Instance);

    private async Task<string> AddReceiptAsync(CookGraph graph, TimeSpan age, ReceiptStatus status = ReceiptStatus.Rejected)
    {
        var key = $"{graph.CookId}/{Guid.CreateVersion7():N}";
        await _store.PutAsync(key, [1, 2, 3], Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.PaymentReceipts.Add(new PaymentReceipt
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            OrderId = graph.OrderId,
            Status = status,
            AmountAtUpload = 35_000,
            ObjectKey = key,
            KeyId = "1",
            SizeBytes = 3,
            ClientRequestId = Guid.NewGuid(),
            UploadedBy = graph.CustomerUserId,
            CreatedAt = DateTimeOffset.UtcNow - age,
        });
        await db.SaveChangesAsync(Ct);
        return key;
    }

    private async Task<List<ReceiptDeletion>> QueueAsync(long cookId)
    {
        await using var db = fixture.CreateContext(cookId: null);
        return await db.ReceiptDeletions.AsNoTracking().Where(row => row.ObjectKey.StartsWith(cookId + "/")).OrderBy(row => row.Id).ToListAsync(Ct);
    }

    private async Task<List<string>> ReceiptKeysAsync(long cookId)
    {
        await using var db = fixture.CreateContext(cookId: null);
        return await db.PaymentReceipts.IgnoreQueryFilters().Where(row => row.CookId == cookId).Select(row => row.ObjectKey).ToListAsync(Ct);
    }

    [Fact]
    public async Task Purge_DeletesOnlyReceiptsOlderThan90Days_QueuesTheirObjects_AndIsIdempotent()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var old = await AddReceiptAsync(graph, TimeSpan.FromDays(91));
        var recent = await AddReceiptAsync(graph, TimeSpan.FromDays(89));
        var paymentsBefore = await CountPaymentsAsync(graph.CookId);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            Assert.Equal(1, await Retention(db).PurgeExpiredAsync(Ct, [graph.CookId]));
        }

        var keys = await ReceiptKeysAsync(graph.CookId);
        Assert.DoesNotContain(old, keys);
        Assert.Contains(recent, keys);
        Assert.Equal([old], (await QueueAsync(graph.CookId)).Select(row => row.ObjectKey));
        Assert.Equal(paymentsBefore, await CountPaymentsAsync(graph.CookId)); // the money stays

        // A second run (a retried job) finds nothing.
        await using (var db = fixture.CreateContext(cookId: null))
        {
            Assert.Equal(0, await Retention(db).PurgeExpiredAsync(Ct, [graph.CookId]));
        }

        Assert.Single(await QueueAsync(graph.CookId));
    }

    [Fact]
    public async Task Deletions_RetryWithAGrowingWait_ThenDeleteTheObject_AndAMissingObjectIsDone()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var key = await AddReceiptAsync(graph, TimeSpan.FromDays(100));
        await using (var db = fixture.CreateContext(cookId: null))
        {
            await Retention(db).PurgeExpiredAsync(Ct, [graph.CookId]);
            await ReceiptRetention.EnqueueAsync(db, $"{graph.CookId}/never-stored", Ct);
        }

        _store.FailDeletes(key, 2);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            Assert.Equal(1, await Retention(db).ProcessDeletionsAsync(Ct, [graph.CookId])); // only the missing object
        }

        var failed = Assert.Single(await QueueAsync(graph.CookId));
        Assert.Equal((key, 1, nameof(ImageStoreUnavailableException)), (failed.ObjectKey, failed.Attempts, failed.LastError));
        Assert.True(failed.NextAttemptAt > DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.True(_store.Objects.ContainsKey(key));

        // Not due yet: untouched. Due again: a second failure waits longer.
        await using (var db = fixture.CreateContext(cookId: null))
        {
            Assert.Equal(0, await Retention(db).ProcessDeletionsAsync(Ct, [graph.CookId]));
            Assert.Equal(1, (await QueueAsync(graph.CookId)).Single().Attempts);
            await MakeDueAsync(db, key);
            await Retention(db).ProcessDeletionsAsync(Ct, [graph.CookId]);
        }

        var second = Assert.Single(await QueueAsync(graph.CookId));
        Assert.Equal(2, second.Attempts);
        Assert.True(second.NextAttemptAt - DateTimeOffset.UtcNow > failed.NextAttemptAt - failed.CreatedAt);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            await MakeDueAsync(db, key);
            Assert.Equal(1, await Retention(db).ProcessDeletionsAsync(Ct, [graph.CookId]));
        }

        Assert.Empty(await QueueAsync(graph.CookId));
        Assert.False(_store.Objects.ContainsKey(key));
    }

    [Fact]
    public async Task ForgetCustomer_DeletesEveryReceiptOfTheUser_Now()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var other = await CookGraph.SeedAsync(fixture, Ct);
        var mine = await AddReceiptAsync(graph, TimeSpan.FromDays(1));
        var theirs = await ReceiptKeysAsync(other.CookId);

        await using (var db = fixture.CreateContext(cookId: null))
        {
            Assert.Equal(2, await Retention(db).ForgetCustomerAsync(graph.CustomerUserId, Ct)); // the graph's pending one and mine
        }

        Assert.Empty(await ReceiptKeysAsync(graph.CookId));
        Assert.Contains(mine, (await QueueAsync(graph.CookId)).Select(row => row.ObjectKey));
        Assert.Equal(2, (await QueueAsync(graph.CookId)).Count);
        Assert.Equal(theirs, await ReceiptKeysAsync(other.CookId));
    }

    [Fact]
    public async Task Enqueue_TakesAKeyOnce()
    {
        var key = $"0/{Guid.CreateVersion7():N}";
        await using var db = fixture.CreateContext(cookId: null);
        await ReceiptRetention.EnqueueAsync(db, key, Ct);
        await ReceiptRetention.EnqueueAsync(db, key, Ct);

        Assert.Equal(1, await db.ReceiptDeletions.CountAsync(row => row.ObjectKey == key, Ct));
    }

    private static Task MakeDueAsync(OshpazimDbContext db, string key) =>
        db.ReceiptDeletions.Where(row => row.ObjectKey == key)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);

    private async Task<int> CountPaymentsAsync(long cookId)
    {
        await using var db = fixture.CreateContext(cookId: null);
        return await db.LedgerEntries.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct);
    }
}
