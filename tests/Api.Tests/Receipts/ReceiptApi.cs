using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Deadlines;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Receipts;

namespace Preppa.Api.Tests.Receipts;

/// <summary>One cook, one Telegram customer with a card order (Plov × 2 = 60 000 + 5 000 delivery), and both sessions.</summary>
internal sealed class ReceiptWorld : IDisposable
{
    public required ApiPostgresFixture Fixture { get; init; }

    public required CustomerWorld World { get; init; }

    public required SeededCustomer Customer { get; init; }

    public required long OrderId { get; init; }

    public required HttpClient CustomerClient { get; init; }

    public required HttpClient CookClient { get; init; }

    public IServiceProvider Services => Fixture.Services;

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<ReceiptWorld> CreateAsync(
        ApiPostgresFixture fixture, bool canMessage = true, string payment = "card", int plov = 2, bool cookChatAccess = true)
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services, plovLimit: 50);
        await DeadlineWorld.WithDbAsync(fixture.Services, db => db.Cooks.IgnoreQueryFilters().Where(cook => cook.Id == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PaymentDetails, """{"card_number": "8600000000000007", "card_holder": "MALIKA K", "card_bank": "Uzcard"}"""), Ct));
        if (!cookChatAccess)
        {
            await DeadlineWorld.WithDbAsync(fixture.Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => bot.BotId == world.Cook.BotId)
                .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.CookChatAccess, false), Ct));
        }

        var (customer, orderId) = await DeadlineWorld.OrderAsync(fixture, world, "Aziz", payment: payment, canMessage: canMessage, lines: [(world.PlovItemId, plov)]);
        return new ReceiptWorld
        {
            Fixture = fixture,
            World = world,
            Customer = customer,
            OrderId = orderId,
            CustomerClient = fixture.CreateClient(customer.Token),
            CookClient = DeadlineWorld.CookClient(fixture, world.Cook),
        };
    }

    public static byte[] Jpeg(int width = 1200, int height = 900) => CookApi.Jpeg(width, height);

    public Task<HttpResponseMessage> UploadAsync(long? orderId = null, byte[]? file = null, Guid? requestId = null, HttpClient? client = null) =>
        UploadWith(client ?? CustomerClient, orderId ?? OrderId, file ?? Jpeg(), requestId ?? Guid.NewGuid());

    public static Task<HttpResponseMessage> UploadWith(HttpClient client, long orderId, byte[] file, Guid requestId)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(content, "file", "chek.jpg");
        form.Add(new StringContent(requestId.ToString()), "clientRequestId");
        return client.PostAsync($"/api/customer/orders/{orderId}/receipts", form, Ct);
    }

    public async Task<CustomerReceiptResponse> UploadOkAsync(Guid? requestId = null)
    {
        using var response = await UploadAsync(requestId: requestId);
        return await CustomerApi.ReadAsync<CustomerReceiptResponse>(Services, response);
    }

    /// <param name="amount">The amount the cook saw; null: an app opened before the amount was sent.</param>
    public Task<HttpResponseMessage> ConfirmAsync(long receiptId, HttpClient? client = null, long? amount = null) =>
        (client ?? CookClient).PostAsJsonAsync(
            $"/api/cook/orders/{OrderId}/receipts/{receiptId}/confirm", amount is { } seen ? (object)new { amount = seen } : new { }, CookApi.Json, Ct);

    public Task<HttpResponseMessage> RejectAsync(long receiptId, string? reason = null) =>
        CookClient.PostAsJsonAsync($"/api/cook/orders/{OrderId}/receipts/{receiptId}/reject", new { reason }, CookApi.Json, Ct);

    public async Task<CookReceiptsResponse> CookReceiptsAsync()
    {
        using var response = await CookClient.GetAsync($"/api/cook/orders/{OrderId}/receipts", Ct);
        return await CustomerApi.ReadAsync<CookReceiptsResponse>(Services, response);
    }

    public Task<CustomerOrderResponse> CustomerOrderAsync() =>
        CustomerApi.GetAsync<CustomerOrderResponse>(Services, CustomerClient, $"/api/customer/orders/{OrderId}");

    public async Task CloseNowAsync()
    {
        using var response = await CookClient.PostAsJsonAsync($"/api/cook/menus/{World.MenuId}/close-now", new { }, CookApi.Json, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    public Task<T> DbAsync<T>(Func<PreppaDbContext, Task<T>> read) => DeadlineWorld.WithDbAsync(Services, read);

    public Task<List<PaymentReceipt>> ReceiptRowsAsync() =>
        DbAsync(db => db.PaymentReceipts.IgnoreQueryFilters().AsNoTracking().Where(row => row.OrderId == OrderId).OrderBy(row => row.Id).ToListAsync(Ct));

    public Task<List<Payment>> PaymentsAsync() =>
        DbAsync(db => db.Payments.IgnoreQueryFilters().AsNoTracking().Where(row => row.CookCustomerId == Customer.ProfileId).OrderBy(row => row.Id).ToListAsync(Ct));

    public Task<List<LedgerEntry>> LedgerAsync() =>
        DbAsync(db => db.LedgerEntries.IgnoreQueryFilters().AsNoTracking().Where(row => row.OrderId == OrderId).OrderBy(row => row.Id).ToListAsync(Ct));

    /// <summary>The customer's ledger balance (negative is debt).</summary>
    public Task<long> BalanceAsync() =>
        DbAsync(db => db.LedgerEntries.IgnoreQueryFilters().Where(row => row.CookCustomerId == Customer.ProfileId).SumAsync(row => row.Amount, Ct));

    public Task<Domain.Orders.Order> OrderRowAsync() =>
        DbAsync(db => db.Orders.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == OrderId, Ct));

    /// <summary>Messages queued to the customer through the cook's bot (payload text), other than the "order accepted" one.</summary>
    public Task<List<string>> CustomerMessagesAsync() =>
        DbAsync(async db => (await db.OutboxMessages.AsNoTracking().Where(row => row.ChatId == Customer.TelegramId && row.Method == "sendMessage")
            .OrderBy(row => row.Id).Select(row => row.Payload).ToListAsync(Ct)).Select(text => text ?? "").Where(text => !text.Contains("Buyurtmangiz qabul qilindi", StringComparison.Ordinal)).ToList());

    /// <summary>Messages queued to the cook's owner (payload text), from whichever bot carried them.</summary>
    public Task<List<string>> CookMessagesAsync() =>
        DbAsync(async db => (await db.OutboxMessages.AsNoTracking().Where(row => row.ChatId == World.Cook.OwnerTelegramId && row.Method == "sendMessage")
            .OrderBy(row => row.Id).Select(row => row.Payload).ToListAsync(Ct)).Select(text => text ?? "").ToList());

    /// <summary>Outbox rows queued to the cook's owner (sendMessage), in order, so tests can check which bot carried them.</summary>
    public Task<List<OutboxMessage>> CookOutboxAsync() =>
        DbAsync(db => db.OutboxMessages.AsNoTracking().Where(row => row.ChatId == World.Cook.OwnerTelegramId && row.Method == "sendMessage")
            .OrderBy(row => row.Id).ToListAsync(Ct));

    /// <summary>Outbox rows queued to the customer after the "order accepted" notice, so tests can check bot and fallback.</summary>
    public Task<List<OutboxMessage>> CustomerOutboxAsync() =>
        DbAsync(async db => (await db.OutboxMessages.AsNoTracking().Where(row => row.ChatId == Customer.TelegramId && row.Method == "sendMessage")
            .OrderBy(row => row.Id).ToListAsync(Ct)).Where(row => row.Payload is not { } text || !text.Contains("Buyurtmangiz qabul qilindi", StringComparison.Ordinal)).ToList());

    public InMemoryStoreView Store => new(Fixture.Factory.Receipts);

    public void Dispose()
    {
        CustomerClient.Dispose();
        CookClient.Dispose();
    }
}

internal readonly record struct InMemoryStoreView(Preppa.Tests.Shared.InMemoryReceiptStore Store)
{
    public byte[]? Object(string key) => Store.Objects.TryGetValue(key, out var bytes) ? bytes : null;
}

/// <summary>Seeds a receipt row with a real encrypted object (as an upload would), for probes that need one.</summary>
internal static class ReceiptSeed
{
    public static async Task<long> AddAsync(IServiceProvider services, long cookId, long cookCustomerId, long orderId, long uploadedBy, ReceiptStatus status = ReceiptStatus.Pending)
    {
        var files = services.GetRequiredService<ReceiptFiles>();
        var stored = await files.SaveAsync(new MemoryStream(CookApi.Jpeg(600, 400)), cookId, TestContext.Current.CancellationToken);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var total = await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.Id == orderId).Select(order => order.Total).SingleAsync(TestContext.Current.CancellationToken);
        var receipt = new PaymentReceipt
        {
            CookId = cookId,
            CookCustomerId = cookCustomerId,
            OrderId = orderId,
            Status = status,
            AmountAtUpload = total,
            ConfirmedAmount = status == ReceiptStatus.Confirmed ? total : null,
            CardLast4 = "0007",
            ObjectKey = stored.ObjectKey,
            KeyId = stored.KeyId,
            SizeBytes = stored.SizeBytes,
            ClientRequestId = Guid.NewGuid(),
            UploadedBy = uploadedBy,
        };
        db.PaymentReceipts.Add(receipt);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return receipt.Id;
    }
}

internal static class HttpAssert
{
    public static async Task StatusAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
    }
}
