using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Billing.Online;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using Wlcm;
using Wlcm.Orders;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: a payment is written only from a re-read WLCM status (state 2, not cancelled, the exact amount), through
/// the same core as "To'landi" (cook lock, compare-and-set, status recovery, "to'lov qabul qilindi"). Money that cannot
/// go on the invoice (already paid or cancelled, wrong amount, a second payment) leaves the invoice alone and tells the
/// owners once; a refund after payment tells them too.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class OnlinePaymentsTests(ApiPostgresFixture fixture)
{
    private static long _nextId = Random.Shared.NextInt64(1_000_000_000, 2_000_000_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    private static long NextId() => Interlocked.Increment(ref _nextId);

    [Fact]
    public async Task Apply_Success_MarksInvoicePaid()
    {
        var (cook, invoice, row) = await SeedAsync(CookStatus.Trial);
        var paymentId = NextId();

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(row.Id, null, Status(row, paymentId: paymentId)));

        var paid = await InvoiceAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Click), (paid.Status, paid.Method));
        Assert.NotNull(paid.PaidAt);
        var stored = await RowAsync(row.Id);
        Assert.Equal((InvoicePaymentOrderStatus.Paid, InvoicePaymentMethod.Click, paymentId), (stored.Status, stored.Provider, stored.PaymentId));
        Assert.NotNull(stored.PaidAt);

        var audit = Assert.Single(await AuditAsync("invoice", invoice.Id, "invoice.paid_online"));
        Assert.Equal(AuditActorType.System, audit.ActorType);
        Assert.Null(audit.ActorUserId);
        var after = JsonNode.Parse(audit.After!)!;
        Assert.Equal(paymentId, after["payment_id"]!.GetValue<long>());
        Assert.Equal(row.WlcmOrderId, after["wlcm_order_id"]!.GetValue<long>());
        Assert.Equal(("click", "paid"), (after["provider"]!.GetValue<string>(), after["status"]!.GetValue<string>()));

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        var message = Assert.Single(await TextsAsync(cook.OwnerTelegramId));
        Assert.Contains("to'lovingiz qabul qilindi", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_PastDueCook_BecomesActive()
    {
        var (cook, _, row) = await SeedAsync(CookStatus.PastDue, dueAt: DateTimeOffset.UtcNow.AddDays(-8));

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(row.Id, null, Status(row)));

        Assert.Equal(CookStatus.Active, (await LoadCookAsync(Services, cook.CookId)).Status);
        var audit = Assert.Single(await AuditAsync("cooks", cook.CookId, "cook.status_auto"));
        Assert.Equal(AuditActorType.System, audit.ActorType);
        Assert.Null(audit.ActorUserId);
        Assert.Equal("invoice_paid", JsonNode.Parse(audit.After!)!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Apply_Twice_SecondIsDuplicate()
    {
        var (cook, _, row) = await SeedAsync();
        var status = Status(row);

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(row.Id, null, status));
        Assert.Equal(OnlinePaymentOutcome.Duplicate, await ApplyAsync(row.Id, status.PaymentId, status));

        Assert.Single(await TextsAsync(cook.OwnerTelegramId));
    }

    [Fact]
    public async Task Apply_OtherPaymentId_IsUnapplied_AlertsOnce()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, row) = await SeedAsync();
        var first = Status(row);
        await ApplyAsync(row.Id, null, first);
        var second = Status(row, paymentId: NextId());

        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, second));
        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, second));

        var stored = await RowAsync(row.Id);
        Assert.Equal((InvoicePaymentOrderStatus.Paid, first.PaymentId), (stored.Status, stored.PaymentId));
        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(invoice.Id)).Status);
        var alert = Assert.Single(await OwnerTextsAsync(owner, cook));
        Assert.Contains("ikkinchi to'lov", alert, StringComparison.Ordinal);
        Assert.Contains("Click orqali 150 000 so'm", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_AmountMismatch_StaysPending()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, row) = await SeedAsync();
        var status = Status(row, amount: row.Amount + 1);

        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, status));

        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        var stored = await RowAsync(row.Id);
        Assert.Equal((InvoicePaymentOrderStatus.Unapplied, status.PaymentId), (stored.Status, stored.PaymentId));
        var alert = Assert.Single(await OwnerTextsAsync(owner, cook));
        Assert.Contains("summa 150 000 so'm bo'lishi kerak edi", alert, StringComparison.Ordinal);
        Assert.Empty(await TextsAsync(cook.OwnerTelegramId));
    }

    [Fact]
    public async Task Apply_InvoiceAlreadyPaidByHand_IsUnapplied()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, row) = await SeedAsync();
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceActions>().MarkPaidAsync(invoice.Id, InvoicePaymentMethod.Card, admin.UserId, Ct);
        }

        var paidAt = (await InvoiceAsync(invoice.Id)).PaidAt!.Value;

        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, Status(row)));

        var stored = await InvoiceAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Paid, InvoicePaymentMethod.Card), (stored.Status, stored.Method));
        Assert.Equal(InvoicePaymentOrderStatus.Unapplied, (await RowAsync(row.Id)).Status);
        var alert = Assert.Single(await OwnerTextsAsync(owner, cook));
        // The owner must see that the invoice was closed by hand and how, before refunding what may be the only real payment.
        Assert.Contains($"hisob-faktura {BillingMessages.Due(paidAt)} da qo'lda to'langan deb belgilangan (karta)", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_InvoicePaidThroughAnotherOrder_SaysWhichApp()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, first) = await SeedAsync();
        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(first.Id, null, Status(first, gateway: "payme")));
        var paidAt = (await InvoiceAsync(invoice.Id)).PaidAt!.Value;
        var late = await RowAsync(invoice, attempt: 1, InvoicePaymentOrderStatus.Cancelled);

        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(late.Id, null, Status(late, gateway: "click")));

        Assert.Equal(InvoicePaymentMethod.Payme, (await InvoiceAsync(invoice.Id)).Method);
        var alert = Assert.Single(await OwnerTextsAsync(owner, cook));
        Assert.Contains($"hisob-faktura {BillingMessages.Due(paidAt)} da Payme orqali allaqachon to'langan", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_InvoiceCancelled_IsUnapplied()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, row) = await SeedAsync();
        await WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).Where(entry => entry.Id == invoice.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(entry => entry.Status, InvoiceStatus.Cancelled), Ct));

        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, Status(row)));

        Assert.Equal(InvoiceStatus.Cancelled, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Unapplied, (await RowAsync(row.Id)).Status);
        Assert.Contains("hisob-faktura bekor qilingan", Assert.Single(await OwnerTextsAsync(owner, cook)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(InvoicePaymentOrderStatus.Cancelled)]
    [InlineData(InvoicePaymentOrderStatus.Unknown)]
    public async Task Apply_LatePaymentOnFinishedRow_NoIndexError(InvoicePaymentOrderStatus finished)
    {
        var (_, invoice, old) = await SeedAsync(rowStatus: finished);
        var live = await RowAsync(invoice, attempt: 1, InvoicePaymentOrderStatus.Open);

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(old.Id, null, Status(old)));

        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Paid, (await RowAsync(old.Id)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Open, (await RowAsync(live.Id)).Status);
    }

    [Fact]
    public async Task Apply_PaidAndCancelledFlag_DoesNotPay()
    {
        var (_, invoice, row) = await SeedAsync();

        var outcome = await ApplyAsync(row.Id, null, Status(row, WlcmPaymentState.CancelledAfterPayment, cancelled: true));

        Assert.Equal(OnlinePaymentOutcome.Cancelled, outcome);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Cancelled, (await RowAsync(row.Id)).Status);
    }

    [Fact]
    public async Task Apply_NotSuccessState_Ignored()
    {
        var (cook, invoice, row) = await SeedAsync();

        Assert.Equal(OnlinePaymentOutcome.Ignored, await ApplyAsync(row.Id, null, Status(row, WlcmPaymentState.Pending, paid: false)));

        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        var stored = await RowAsync(row.Id);
        Assert.Equal((InvoicePaymentOrderStatus.Open, (long?)null), (stored.Status, stored.PaymentId));
        Assert.Empty(await TextsAsync(cook.OwnerTelegramId));
    }

    [Fact]
    public async Task Apply_RefundAfterPaid_AlertsOwners()
    {
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (cook, invoice, row) = await SeedAsync();
        var paid = Status(row);
        await ApplyAsync(row.Id, null, paid);
        var refunded = Status(row, WlcmPaymentState.CancelledAfterPayment, paymentId: paid.PaymentId, cancelled: true);

        Assert.Equal(OnlinePaymentOutcome.RefundAlerted, await ApplyAsync(row.Id, null, refunded));
        Assert.Equal(OnlinePaymentOutcome.RefundAlerted, await ApplyAsync(row.Id, null, refunded));

        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(invoice.Id)).Status);
        Assert.Equal(InvoicePaymentOrderStatus.Paid, (await RowAsync(row.Id)).Status);
        Assert.Contains("WLCM'da qaytarildi", Assert.Single(await OwnerTextsAsync(owner, cook)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_UnknownGateway_UsesLastProvider()
    {
        var (_, invoice, row) = await SeedAsync(lastProvider: InvoicePaymentMethod.Payme);

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(row.Id, null, Status(row, gateway: "weird")));

        Assert.Equal(InvoicePaymentMethod.Payme, (await InvoiceAsync(invoice.Id)).Method);
        Assert.Equal(InvoicePaymentMethod.Payme, (await RowAsync(row.Id)).Provider);
    }

    [Fact]
    public async Task Apply_SandboxKeysInProduction_PaysOnlyListedCooks()
    {
        // An order opened before the cook left the list, or made some other way: a test payment never closes an invoice.
        var owner = await ApiSeed.SeedAdminAsync(Services, AdminRole.Owner);
        var (_, testInvoice, testRow) = await SeedAsync();
        var (cook, invoice, row) = await SeedAsync();
        await using var factory = SandboxHost.Create(fixture.ConnectionString, testInvoice.CookId.ToString());
        var status = Status(row);

        Assert.Equal(OnlinePaymentOutcome.Paid, await ApplyAsync(testRow.Id, null, Status(testRow), factory.Services));
        Assert.Equal(OnlinePaymentOutcome.Unapplied, await ApplyAsync(row.Id, null, status, factory.Services));
        Assert.Equal(OnlinePaymentOutcome.Duplicate, await ApplyAsync(row.Id, null, status, factory.Services));

        Assert.Equal(InvoiceStatus.Paid, (await InvoiceAsync(testInvoice.Id)).Status);
        Assert.Equal(InvoiceStatus.Pending, (await InvoiceAsync(invoice.Id)).Status);
        var stored = await RowAsync(row.Id);
        Assert.Equal((InvoicePaymentOrderStatus.Unapplied, status.PaymentId), (stored.Status, stored.PaymentId));
        Assert.Empty(await TextsAsync(cook.OwnerTelegramId));
        Assert.Contains("bu sinov to'lovi (WLCM sandbox), haqiqiy pul emas", Assert.Single(await OwnerTextsAsync(owner, cook)), StringComparison.Ordinal);
    }

    private async Task<OnlinePaymentOutcome> ApplyAsync(long rowId, long? eventPaymentId, WlcmOrderInfo status, IServiceProvider? host = null)
    {
        await using var scope = (host ?? Services).CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OnlinePayments>().ApplyAsync(rowId, eventPaymentId, status, Ct);
    }

    /// <summary>A cook with a pending 150 000 invoice and its open WLCM order row.</summary>
    private async Task<(SeededCook Cook, Invoice Invoice, InvoicePaymentOrder Row)> SeedAsync(
        CookStatus status = CookStatus.Active,
        DateTimeOffset? dueAt = null,
        InvoicePaymentOrderStatus rowStatus = InvoicePaymentOrderStatus.Open,
        InvoicePaymentMethod lastProvider = InvoicePaymentMethod.Click)
    {
        await CardAsync(Services);
        var cook = await CookAsync(Services, status, lastActiveAt: DateTimeOffset.UtcNow, name: "Onlayn " + Guid.NewGuid().ToString("N")[..8]);
        var invoice = await BillingSeed.InvoiceAsync(
            Services, cook.CookId, new DateOnly(2026, 11, 1), dueAt ?? DateTimeOffset.UtcNow.AddDays(3), amount: 150_000);
        return (cook, invoice, await RowAsync(invoice, attempt: 0, rowStatus, lastProvider));
    }

    private Task<InvoicePaymentOrder> RowAsync(
        Invoice invoice, int attempt, InvoicePaymentOrderStatus status, InvoicePaymentMethod lastProvider = InvoicePaymentMethod.Click) =>
        WithDbAsync(Services, async db =>
        {
            var row = new InvoicePaymentOrder
            {
                CookId = invoice.CookId,
                InvoiceId = invoice.Id,
                Attempt = attempt,
                ExternalId = $"test-{invoice.Id}-{attempt}",
                WlcmOrderId = NextId(),
                Amount = invoice.Amount,
                Status = status,
                LastProvider = lastProvider,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.InvoicePaymentOrders.Add(row);
            await db.SaveChangesAsync(Ct);
            return row;
        });

    private static WlcmOrderInfo Status(
        InvoicePaymentOrder row,
        WlcmPaymentState state = WlcmPaymentState.Success,
        long? paymentId = null,
        long? amount = null,
        string? gateway = "click",
        bool cancelled = false,
        bool paid = true) =>
        new(
            row.WlcmOrderId!.Value, row.ExternalId, paymentId ?? NextId(), UzsAmount.FromSom(amount ?? row.Amount),
            cancelled ? WlcmOrderStatus.Cancelled : paid ? WlcmOrderStatus.Paid : WlcmOrderStatus.Pending,
            state, gateway, TransactionId: null, IsPaid: paid, IsPending: !paid && !cancelled, IsCancelled: cancelled, IsCompleted: paid,
            ErrorCode: null, ErrorMessage: null, CreatedAt: null, UpdatedAt: null, PerformedAt: null, FiscalUrl: null);

    private Task<Invoice> InvoiceAsync(long id) =>
        WithDbAsync(Services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == id, Ct));

    private Task<InvoicePaymentOrder> RowAsync(long id) =>
        WithDbAsync(Services, db => db.InvoicePaymentOrders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(entry => entry.Id == id, Ct));

    private Task<List<AuditLogEntry>> AuditAsync(string entity, long id, string action) =>
        WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.Entity == entity && entry.EntityId == id.ToString() && entry.Action == action).ToListAsync(Ct));

    /// <summary>Texts queued for the chat, in order.</summary>
    private async Task<List<string>> TextsAsync(long chatId)
    {
        var payloads = await WithDbAsync(Services, db => db.OutboxMessages
            .Where(message => message.ChatId == chatId && message.Payload != null)
            .OrderBy(message => message.Id).Select(message => message.Payload!).ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)?["text"]?.GetValue<string>()).OfType<string>()];
    }

    /// <summary>The owner's alerts about this cook (every test's owner alerts reach every owner).</summary>
    private async Task<List<string>> OwnerTextsAsync(SeededAdmin owner, SeededCook cook)
    {
        var name = (await LoadCookAsync(Services, cook.CookId)).DisplayName;
        return [.. (await TextsAsync(owner.TelegramId)).Where(text => text.Contains(name, StringComparison.Ordinal))];
    }
}
