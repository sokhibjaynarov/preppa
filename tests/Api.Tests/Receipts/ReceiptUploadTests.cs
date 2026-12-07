using System.Net;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Receipts;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Oshpazim.Api.Tests.Receipts;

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
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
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
}
