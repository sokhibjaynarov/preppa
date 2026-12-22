using System.Net;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Receipts;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Preppa.Api.Tests.Receipts;

/// <summary>Step 16: the customer uploads a transfer receipt for their own card order (SPEC "Karta cheki").</summary>
public sealed class ReceiptUploadTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upload_StoresOnlyCiphertext_TellsTheCook_AndBothSidesSeeTheImage()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);

        using var response = await w.UploadAsync(file: ReceiptWorld.Jpeg(3200, 2400));
        await HttpAssert.StatusAsync(response, HttpStatusCode.Created);
        var receipt = await CustomerApi.ReadAsync<CustomerReceiptResponse>(w.Services, response);

        Assert.Equal((ReceiptStatus.Pending, 65_000L, "0007", "MALIKA K"), (receipt.Status, receipt.AmountAtUpload, receipt.CardLast4, receipt.CardHolder));
        var row = Assert.Single(await w.ReceiptRowsAsync());
        Assert.Equal("1", row.KeyId);
        Assert.StartsWith($"{w.World.Cook.CookId}/", row.ObjectKey);
        var stored = w.Store.Object(row.ObjectKey)!;
        Assert.Equal(stored.Length, row.SizeBytes);
        Assert.True(stored.AsSpan().IndexOf("WEBP"u8) < 0, "the bucket must hold only ciphertext");

        // One cook message per upload (through CookMessenger).
        var cookMessage = Assert.Single(await w.CookMessagesAsync(), text => text.Contains("65 000", StringComparison.Ordinal) && text.Contains("Aziz", StringComparison.Ordinal));
        Assert.Contains($"#{w.OrderId}", cookMessage, StringComparison.Ordinal);

        foreach (var (client, path) in new[]
        {
            (w.CustomerClient, $"/api/customer/orders/{w.OrderId}/receipts/{receipt.Id}/image"),
            (w.CookClient, $"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/image"),
        })
        {
            using var image = await client.GetAsync(path, Ct);
            await HttpAssert.StatusAsync(image, HttpStatusCode.OK);
            Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
            Assert.True(image.Headers.CacheControl is { Private: true, NoStore: true }, image.Headers.CacheControl?.ToString());
            Assert.Equal("nosniff", string.Join(",", image.Headers.GetValues("X-Content-Type-Options")));
            using var bitmap = SKBitmap.Decode(await image.Content.ReadAsByteArrayAsync(Ct));
            Assert.Equal((1600, 1200), (bitmap.Width, bitmap.Height));
        }

        var order = await w.CustomerOrderAsync();
        Assert.Equal([receipt.Id], order.Receipts.Select(item => item.Id));
        Assert.Equal(4, order.ReceiptAttemptsLeft);
    }

    [Fact]
    public async Task SameRequestId_ReturnsTheSameReceipt_EvenInParallel()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var requestId = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => w.UploadAsync(requestId: requestId)));
        var ids = new List<long>();
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
                ids.Add((await CustomerApi.ReadAsync<CustomerReceiptResponse>(w.Services, response)).Id);
            }
        }

        Assert.Single(ids.Distinct());
        Assert.Single(await w.ReceiptRowsAsync());

        // The objects of the losing parallel uploads are queued for deletion, never left behind.
        var keep = (await w.ReceiptRowsAsync()).Single().ObjectKey;
        var queued = await w.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.ReceiptDeletions.Select(row => row.ObjectKey).Where(key => key.StartsWith(w.World.Cook.CookId + "/")), Ct));
        Assert.DoesNotContain(keep, queued);
        Assert.Single(await w.CookMessagesAsync(), text => text.Contains($"#{w.OrderId}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refusals_HaveTheirOwnCodes()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        using var cash = await ReceiptWorld.CreateAsync(fixture, payment: "cash");

        using (var response = await cash.UploadAsync())
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "receipt_not_card");
        }

        using (var response = await w.UploadAsync(file: [1, 2, 3, 4]))
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "not_an_image");
        }

        using (var response = await w.UploadAsync(file: new byte[Infrastructure.Images.ImageProcessor.MaxBytes + 10]))
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "too_large");
        }

        // A decompression bomb: 12000×9000 (108 MP) in the JPEG header, refused before any pixel is decoded.
        using (var response = await w.UploadAsync(file: WithFrameSize(ReceiptWorld.Jpeg(64, 48), 12000, 9000)))
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "too_many_pixels");
        }

        Assert.Empty(await w.ReceiptRowsAsync());
        await w.UploadOkAsync();
        using (var response = await w.UploadAsync())
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "receipt_exists");
        }

        // Another customer's order: 404, as if it did not exist.
        using (var response = await ReceiptWorld.UploadWith(cash.CustomerClient, w.OrderId, ReceiptWorld.Jpeg(), Guid.NewGuid()))
        {
            await HttpAssert.StatusAsync(response, HttpStatusCode.NotFound);
        }

        // The cook's read-only "customer view".
        using var preview = fixture.CreateClient(await CustomerApi.PreviewTokenAsync(fixture, w.World.Cook));
        using (var response = await ReceiptWorld.UploadWith(preview, w.OrderId, ReceiptWorld.Jpeg(), Guid.NewGuid()))
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Forbidden, "cook_preview");
        }
    }

    /// <summary>One gate for dish photos and receipts (SPEC: at most 2 conversions at once): a busy gate makes a receipt wait.</summary>
    [Fact]
    public async Task ReceiptConversion_WaitsForTheImageGateOfDishPhotos()
    {
        var gate = fixture.Services.GetRequiredService<ImageGate>();
        var files = fixture.Services.GetRequiredService<ReceiptFiles>();
        using var release = new ManualResetEventSlim();
        using var bothHeld = new CountdownEvent(2);
        var holders = Enumerable.Range(0, 2).Select(_ => Task.Run(() => gate.RunAsync(
            () =>
            {
                bothHeld.Signal();
                release.Wait(TimeSpan.FromSeconds(30));
            },
            Ct), Ct)).ToList();
        Task<StoredReceipt> save;
        try
        {
            Assert.True(bothHeld.Wait(TimeSpan.FromSeconds(30), Ct), "the two slots of the gate were not both taken");
            save = files.SaveAsync(new MemoryStream(ReceiptWorld.Jpeg(600, 400)), cookId: 1, Ct);
            await Task.Delay(300, Ct); // a conversion this small is done long before, if nothing holds it
            Assert.False(save.IsCompleted);
        }
        finally
        {
            release.Set();
        }

        await Task.WhenAll(holders);
        await files.DeleteAsync((await save).ObjectKey, Ct);
    }

    [Fact]
    public async Task ConfirmedReceipt_NoSecondUpload()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        using (var confirm = await w.ConfirmAsync(receipt.Id))
        {
            await HttpAssert.StatusAsync(confirm, HttpStatusCode.OK);
        }

        using var response = await w.UploadAsync();

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "receipt_exists");
        Assert.Single(await w.ReceiptRowsAsync());
    }


    [Fact]
    public async Task CancelledOrder_AndTheSixthAttempt_AreRefused()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var receipt = await w.UploadOkAsync();
            using var reject = await w.RejectAsync(receipt.Id, "noto'g'ri summa");
            await HttpAssert.StatusAsync(reject, HttpStatusCode.OK);
        }

        Assert.Equal(0, (await w.CustomerOrderAsync()).ReceiptAttemptsLeft);
        using (var response = await w.UploadAsync())
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "receipt_attempts_exceeded");
        }

        using var other = await ReceiptWorld.CreateAsync(fixture);
        using (var cancel = await other.CustomerClient.PostAsync($"/api/customer/orders/{other.OrderId}/cancel", null, Ct))
        {
            await HttpAssert.StatusAsync(cancel, HttpStatusCode.OK);
        }

        using (var response = await other.UploadAsync())
        {
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "order_cancelled");
        }
    }

    /// <summary>
    /// The image is in the bucket before its row is written: when the insert fails for any reason (here the cook's message
    /// throws inside the transaction), the object is queued for deletion, never left in the bucket with no row.
    /// </summary>
    [Fact]
    public async Task StoredObject_WhoseRowFails_IsQueuedForDeletion()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var stored = await w.Services.GetRequiredService<ReceiptFiles>().SaveAsync(new MemoryStream(ReceiptWorld.Jpeg()), w.World.Cook.CookId, Ct);

        await using (var scope = w.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.Tenancy.CookTenant>().SetCook(w.World.Cook.CookId);
            var receipts = scope.ServiceProvider.GetRequiredService<Infrastructure.Orders.PaymentReceipts>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => receipts.AddAsync(
                w.OrderId, w.Customer.ProfileId!.Value, w.Customer.UserId, Guid.NewGuid(), stored,
                (_, _, _) => throw new InvalidOperationException("the message could not be queued")));
        }

        Assert.Empty(await w.ReceiptRowsAsync());
        var queued = await w.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.ReceiptDeletions.Where(row => row.ObjectKey == stored.ObjectKey).Select(row => row.ObjectKey), Ct));
        Assert.Single(queued);
    }

    /// <summary>Past 90 days the receipt is purged: its image answers 404 to both sides, and its object leaves the bucket.</summary>
    [Fact]
    public async Task PurgedReceipt_ImageIs404_ForBothSides()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        var key = (await w.ReceiptRowsAsync()).Single().ObjectKey;
        await w.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdateAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(db.PaymentReceipts).Where(row => row.Id == receipt.Id),
            set => set.SetProperty(row => row.CreatedAt, DateTimeOffset.UtcNow.AddDays(-91)),
            Ct));

        await using (var scope = w.Services.CreateAsyncScope())
        {
            var retention = scope.ServiceProvider.GetRequiredService<ReceiptRetention>();
            Assert.Equal(1, await retention.PurgeExpiredAsync(Ct, [w.World.Cook.CookId]));
            await retention.ProcessDeletionsAsync(Ct, [w.World.Cook.CookId]);
        }

        foreach (var (client, path) in new[]
        {
            (w.CustomerClient, $"/api/customer/orders/{w.OrderId}/receipts/{receipt.Id}/image"),
            (w.CookClient, $"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/image"),
        })
        {
            using var image = await client.GetAsync(path, Ct);
            await HttpAssert.StatusAsync(image, HttpStatusCode.NotFound);
        }

        Assert.Null(w.Store.Object(key));
        Assert.Empty((await w.CustomerOrderAsync()).Receipts);
    }

    [Fact]
    public async Task StoreDown_Is503_AndNothingIsSaved()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        fixture.Factory.Receipts.FailPuts($"{w.World.Cook.CookId}/", 1);

        using var response = await w.UploadAsync();

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "receipts_unavailable");
        Assert.Empty(await w.ReceiptRowsAsync());
        Assert.Empty(await w.CookMessagesAsync());
    }

    /// <summary>An object that does not decrypt (tampered, or a key that was lost) is never served as an image.</summary>
    [Fact]
    public async Task TamperedObject_IsNotServed()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        var row = Assert.Single(await w.ReceiptRowsAsync());
        var bytes = (byte[])w.Store.Object(row.ObjectKey)!.Clone();
        bytes[^3] ^= 0x10;
        fixture.Factory.Receipts.Overwrite(row.ObjectKey, bytes);

        using var image = await w.CookClient.GetAsync($"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/image", Ct);

        await CustomerApi.AssertProblemAsync(image, HttpStatusCode.ServiceUnavailable, "receipts_unavailable");

        // A failed decrypt means a lost key or a changed object: an error with the receipt and key ids, never the object key.
        var logged = Assert.Single(fixture.Logs.Entries, entry => entry.StartsWith("[Error]", StringComparison.Ordinal) && entry.Contains($"Receipt {receipt.Id} did not decrypt", StringComparison.Ordinal));
        Assert.Contains("key id 1", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(row.ObjectKey, logged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImageOfAnotherCustomerOrCook_Is404_AndNoTokenIs401()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        using var other = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();

        using (var foreign = await other.CustomerClient.GetAsync($"/api/customer/orders/{w.OrderId}/receipts/{receipt.Id}/image", Ct))
        {
            await HttpAssert.StatusAsync(foreign, HttpStatusCode.NotFound);
        }

        // The other customer's own order id with this receipt id: still 404 (the receipt must belong to the order).
        using (var mixed = await other.CustomerClient.GetAsync($"/api/customer/orders/{other.OrderId}/receipts/{receipt.Id}/image", Ct))
        {
            await HttpAssert.StatusAsync(mixed, HttpStatusCode.NotFound);
        }

        using (var cook = await other.CookClient.GetAsync($"/api/cook/orders/{w.OrderId}/receipts/{receipt.Id}/image", Ct))
        {
            await HttpAssert.StatusAsync(cook, HttpStatusCode.NotFound);
        }

        using var anonymous = fixture.CreateClient();
        using (var none = await anonymous.GetAsync($"/api/customer/orders/{w.OrderId}/receipts/{receipt.Id}/image", Ct))
        {
            await HttpAssert.StatusAsync(none, HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task NotConfigured_ReceiptsAreUnavailable()
    {
        var files = new ReceiptFiles(new UnconfiguredStoreForTest(), cipher: null, fixture.Services.GetRequiredService<Infrastructure.Images.ImageGate>());

        Assert.False(files.IsConfigured);
        await Assert.ThrowsAsync<Infrastructure.Images.ImageStoreUnavailableException>(
            () => files.SaveAsync(new MemoryStream(ReceiptWorld.Jpeg(100, 100)), 1, Ct));
    }

    private sealed class UnconfiguredStoreForTest : IReceiptStore
    {
        public bool IsConfigured => false;

        public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken) => throw new Infrastructure.Images.ImageStoreUnavailableException();

        public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken) => throw new Infrastructure.Images.ImageStoreUnavailableException();

        public Task DeleteAsync(string key, CancellationToken cancellationToken) => throw new Infrastructure.Images.ImageStoreUnavailableException();
    }

    /// <summary>Rewrites the frame size in a JPEG's SOF header; the scan data stays the original size.</summary>
    private static byte[] WithFrameSize(byte[] jpeg, int width, int height)
    {
        var copy = (byte[])jpeg.Clone();
        for (var i = 2; i < copy.Length - 9; i++)
        {
            if (copy[i] == 0xFF && copy[i + 1] is 0xC0 or 0xC1 or 0xC2)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(i + 5), (ushort)height);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(i + 7), (ushort)width);
                return copy;
            }
        }

        throw new ArgumentException("No SOF marker.", nameof(jpeg));
    }
}
