using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Receipts;
using Preppa.Infrastructure.Tests.Tenancy;
using Preppa.Tests.Shared;

namespace Preppa.Infrastructure.Tests.Receipts;

/// <summary>
/// Step 16 (SPEC "Karta cheki" → "Maxfiylik va saqlash muddati"): receipts go 90 days after the upload, the row at once and
/// the R2 object through the <c>receipt_deletions</c> queue, retried with a growing wait. Every run is limited to its own
/// cooks, so parallel tests sharing the database do not touch each other's rows.
/// </summary>
public sealed class ReceiptRetentionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryReceiptStore _store = new();

    private ReceiptRetention Retention(PreppaDbContext db) =>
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

    /// <summary>An erasure that is rolled back keeps the receipts and queues none of their images.</summary>
    [Fact]
    public async Task Forget_DeletesEveryReceiptOfTheProfiles_InTheCallersTransaction()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var other = await CookGraph.SeedAsync(fixture, Ct);
        await AddReceiptAsync(graph, TimeSpan.FromDays(1));
        var mine = await ReceiptKeysAsync(graph.CookId); // the graph's pending one and this
        var theirs = await ReceiptKeysAsync(other.CookId);

        await using var db = fixture.CreateContext(cookId: null);
        await using (await db.Database.BeginTransactionAsync(Ct))
        {
            await ReceiptRetention.ForgetAsync(db, [graph.CookCustomerId], Ct);
        }

        Assert.Equal(2, mine.Count);
        Assert.Equal(mine, await ReceiptKeysAsync(graph.CookId));
        Assert.Empty(await QueueAsync(graph.CookId));

        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            await ReceiptRetention.ForgetAsync(db, [graph.CookCustomerId], Ct);
            await transaction.CommitAsync(Ct);
        }

        Assert.Empty(await ReceiptKeysAsync(graph.CookId));
        Assert.Equal(mine.Order(), (await QueueAsync(graph.CookId)).Select(row => row.ObjectKey).Order());
        Assert.Equal(theirs, await ReceiptKeysAsync(other.CookId));
    }

    /// <summary>
    /// The upload's commit fails here in both cases. The server did it and its answer was lost (a dropped connection, a
    /// timeout): the receipt is saved and keeps its image. It was never done: the object is an orphan and goes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Upload_WhoseCommitFails_QueuesItsObject_OnlyWhenNoReceiptHoldsIt(bool committed)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            await db.PaymentReceipts.IgnoreQueryFilters().Where(row => row.CookId == graph.CookId).ExecuteDeleteAsync(Ct);
            await db.Orders.IgnoreQueryFilters().Where(row => row.Id == graph.OrderId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.PaymentMethod, OrderPaymentMethod.Card), Ct);
        }

        var stored = new StoredReceipt($"{graph.CookId}/{Guid.CreateVersion7():N}", "1", 3);
        await using (var db = fixture.CreateContext(graph.CookId, new FailingCommit(committed)))
        {
            await Assert.ThrowsAsync<TimeoutException>(() => new PaymentReceipts(db, TimeProvider.System)
                .AddAsync(graph.OrderId, graph.CookCustomerId, graph.CustomerUserId, Guid.NewGuid(), stored, beforeCommit: null));
        }

        Assert.Equal(committed ? [stored.ObjectKey] : [], await ReceiptKeysAsync(graph.CookId));
        Assert.Equal(committed ? [] : [stored.ObjectKey], (await QueueAsync(graph.CookId)).Select(row => row.ObjectKey));
    }

    /// <summary>Queued while the upload's commit was still running: by the time the job comes the receipt is there, so its image stays.</summary>
    [Fact]
    public async Task Deletions_AnObjectAReceiptHolds_LeavesTheQueue_AndStaysInTheBucket()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var key = await AddReceiptAsync(graph, TimeSpan.FromMinutes(1));
        await using (var db = fixture.CreateContext(cookId: null))
        {
            await ReceiptRetention.EnqueueAsync(db, key, Ct);

            Assert.Equal(0, await Retention(db).ProcessDeletionsAsync(Ct, [graph.CookId]));
        }

        Assert.Empty(await QueueAsync(graph.CookId));
        Assert.True(_store.Objects.ContainsKey(key));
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

    private static Task MakeDueAsync(PreppaDbContext db, string key) =>
        db.ReceiptDeletions.Where(row => row.ObjectKey == key)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);

    private async Task<int> CountPaymentsAsync(long cookId)
    {
        await using var db = fixture.CreateContext(cookId: null);
        return await db.LedgerEntries.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct);
    }

    /// <summary>The commit fails for the caller: after the server did it, or before it was sent.</summary>
    private sealed class FailingCommit(bool committed) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            committed ? ValueTask.FromResult(result) : throw new TimeoutException("Injected: the commit was not sent.");

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("Injected: the answer to the commit was lost.");
    }
}
