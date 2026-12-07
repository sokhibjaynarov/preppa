using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Images;

namespace Oshpazim.Api.Tests.Receipts;

/// <summary>Step 16, independent review: the holes the first pass left (after-close method change, plaintext temp files) and the races it never raced.</summary>
public sealed class ReceiptReviewTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CookSwitchesAfterTheClose_FromCardToCash_RejectsThePendingReceipt()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        await w.CloseNowAsync();

        using (var change = await w.CookClient.PutAsJsonAsync(
            $"/api/cook/orders/{w.OrderId}",
            new { addressId = w.World.AddressId, items = new[] { new { menuItemId = w.World.PlovItemId, qty = 2 } }, paymentMethod = "cash" },
            CookApi.Json,
            Ct))
        {
            await HttpAssert.StatusAsync(change, HttpStatusCode.OK);
        }

        // A receipt for an order that is no longer paid by card is turned down by the system (no reason, no message) ...
        var row = (await w.ReceiptRowsAsync()).Single();
        Assert.Equal((ReceiptStatus.Rejected, (long?)null), (row.Status, row.DecidedBy));

        // ... so the cook cannot pay a cash order "by card" through it.
        using var confirm = await w.ConfirmAsync(receipt.Id);
        await CustomerApi.AssertProblemAsync(confirm, HttpStatusCode.Conflict, "receipt_rejected");
        Assert.Empty(await w.PaymentsAsync());
    }

    [Fact]
    public async Task ConfirmAndRejectInParallel_ExactlyOneDecisionWins()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();

        var calls = new List<Task<HttpResponseMessage>>();
        for (var i = 0; i < 3; i++)
        {
            calls.Add(w.ConfirmAsync(receipt.Id));
            calls.Add(w.RejectAsync(receipt.Id, "no"));
        }

        var codes = new List<HttpStatusCode>();
        foreach (var response in await Task.WhenAll(calls))
        {
            using (response)
            {
                codes.Add(response.StatusCode);
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(Ct));
            }
        }

        var row = (await w.ReceiptRowsAsync()).Single();
        Assert.NotEqual(ReceiptStatus.Pending, row.Status);
        var order = await w.OrderRowAsync();
        Assert.Equal(row.Status == ReceiptStatus.Confirmed ? PaidStatus.Paid : PaidStatus.Unpaid, order.PaidStatus);

        // A decision is one message to the customer, whichever won.
        Assert.Single(await w.CustomerMessagesAsync());
    }

    [Fact]
    public async Task ParallelUploadsWithDifferentRequestIds_KeepOneReceipt_AndQueueTheOthersObjects()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => w.UploadAsync()));
        var codes = new List<HttpStatusCode>();
        foreach (var response in responses)
        {
            using (response)
            {
                codes.Add(response.StatusCode);
            }
        }

        Assert.Single(codes, code => code == HttpStatusCode.Created);
        Assert.All(codes.Where(code => code != HttpStatusCode.Created), code => Assert.Equal(HttpStatusCode.Conflict, code));
        var keep = Assert.Single(await w.ReceiptRowsAsync()).ObjectKey;
        var queued = await w.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.ReceiptDeletions.Select(row => row.ObjectKey).Where(key => key.StartsWith(w.World.Cook.CookId + "/")), Ct));
        Assert.DoesNotContain(keep, queued);
        // Every object that reached the bucket is either the receipt's or queued for deletion (a refused upload stores nothing).
        var stored = fixture.Factory.Receipts.Objects.Keys.Where(key => key.StartsWith(w.World.Cook.CookId + "/", StringComparison.Ordinal)).ToList();
        Assert.Equal(stored.Where(key => key != keep).Order(), queued.Order());
        Assert.Single(await w.CookMessagesAsync(), text => text.Contains($"#{w.OrderId}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CookCancelsAfterTheClose_AnOrderPaidByAConfirmedReceipt_RefundsOnce()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        var receipt = await w.UploadOkAsync();
        (await w.ConfirmAsync(receipt.Id)).Dispose();
        await w.CloseNowAsync();

        for (var i = 0; i < 2; i++)
        {
            using var cancel = await w.CookClient.PostAsJsonAsync($"/api/cook/orders/{w.OrderId}/cancel", new { }, CookApi.Json, Ct);
            await HttpAssert.StatusAsync(cancel, HttpStatusCode.OK);
        }

        Assert.Equal(0, await w.BalanceAsync());
        Assert.Equal(
            [(LedgerEntryType.OrderCharge, -65_000L), (LedgerEntryType.Payment, 65_000L), (LedgerEntryType.Adjustment, 65_000L), (LedgerEntryType.Refund, -65_000L)],
            (await w.LedgerAsync()).Select(entry => (entry.Type, entry.Amount)));
    }

    [Fact]
    public void ReceiptUpload_IsBufferedInMemory_SoThePlaintextImageNeverTouchesTheDisk()
    {
        // ASP.NET Core spools a multipart body above 64 KB to a temp file (plaintext, on the server's disk) unless the
        // endpoint raises the memory threshold; the 10 MB limit plus overhead fits in memory.
        var endpoints = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var upload = Assert.Single(
            endpoints,
            endpoint => endpoint.RoutePattern.RawText == "/api/customer/orders/{id:long}/receipts"
                && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST"));
        var limits = Assert.IsType<RequestFormLimitsAttribute>(upload.Metadata.GetMetadata<RequestFormLimitsAttribute>());
        Assert.True(limits.MemoryBufferThreshold >= ImageProcessor.MaxBytes + (1024 * 1024), $"threshold {limits.MemoryBufferThreshold}");
    }
}
