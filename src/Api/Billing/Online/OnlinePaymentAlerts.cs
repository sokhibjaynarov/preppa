using System.Globalization;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Wlcm;
using Wlcm.Orders;

namespace Preppa.Api.Billing.Online;

/// <summary>Why WLCM money did not go on its invoice (the <c>owner.wlcm_reason.*</c> texts).</summary>
public enum UnappliedReason
{
    /// <summary>The invoice was already paid (by hand or by another payment).</summary>
    InvoicePaid,

    InvoiceCancelled,

    /// <summary>The paid amount is not the order's amount.</summary>
    AmountMismatch,

    /// <summary>The order already took another payment.</summary>
    SecondPayment,
}

/// <summary>
/// The owners' alerts about WLCM money (step 19c), each once per event: money that did not go on its invoice (key
/// <c>wlcm-unapplied:&lt;paymentId&gt;</c>), so the owner can return it from the WLCM dashboard, and a refund of a paid
/// order (key <c>wlcm-refunded:&lt;orderId&gt;</c>), and a paid order of this environment the database does not have
/// (key <c>wlcm-orphan:&lt;orderId&gt;:&lt;paymentId&gt;</c>). Queued on the caller's context: the caller saves.
/// </summary>
public sealed class OnlinePaymentAlerts(PlatformAlerts alerts, BotTexts texts)
{
    public async Task UnappliedAsync(
        string cookName,
        Invoice invoice,
        InvoicePaymentMethod provider,
        UzsAmount amount,
        long orderAmount,
        long? paymentId,
        long wlcmOrderId,
        UnappliedReason reason,
        CancellationToken cancellationToken)
    {
        var key = "wlcm-unapplied:" + (paymentId?.ToString(CultureInfo.InvariantCulture) ?? "order-" + wlcmOrderId.ToString(CultureInfo.InvariantCulture));

        // NotifyOwnersOnceAsync takes the values per owner language synchronously: the reason is read for each first.
        var reasons = new Dictionary<Language, string>();
        foreach (var language in Enum.GetValues<Language>())
        {
            reasons[language] = await texts.GetAsync(ReasonKey(reason), language, null, cancellationToken, ReasonValues(reason, invoice, orderAmount, language));
        }

        await alerts.NotifyOwnersOnceAsync(
            key,
            "owner.wlcm_payment_unapplied",
            language =>
            [
                ("cook", cookName), ("provider", OnlineProviders.Label(provider)), ("amount", Money(amount, language)),
                ("period", BillingMessages.Period(invoice)), ("reason", reasons[language]),
            ],
            cancellationToken);
    }

    public Task RefundedAsync(
        string cookName, Invoice invoice, InvoicePaymentMethod provider, UzsAmount amount, long wlcmOrderId, CancellationToken cancellationToken) =>
        alerts.NotifyOwnersOnceAsync(
            "wlcm-refunded:" + wlcmOrderId.ToString(CultureInfo.InvariantCulture),
            "owner.wlcm_refunded",
            language =>
            [
                ("cook", cookName), ("period", BillingMessages.Period(invoice)), ("provider", OnlineProviders.Label(provider)),
                ("amount", Money(amount, language)),
            ],
            cancellationToken);

    /// <summary>A paid order with this environment's prefix but no row here; false when already reported.</summary>
    public Task<bool> OrphanAsync(WlcmOrderInfo status, CancellationToken cancellationToken) =>
        alerts.NotifyOwnersOnceAsync(
            string.Create(CultureInfo.InvariantCulture, $"wlcm-orphan:{status.OrderId}:{status.PaymentId?.ToString(CultureInfo.InvariantCulture) ?? "none"}"),
            "owner.wlcm_orphan",
            language =>
            [
                ("amount", Money(status.Amount, language)),
                ("order", string.Create(CultureInfo.InvariantCulture, $"{status.ExternalOrderId}, WLCM #{status.OrderId}")),
            ],
            cancellationToken);

    /// <summary>Whole so'm as the bot writes money; a fraction of a so'm (never seen) is dropped.</summary>
    private static string Money(UzsAmount amount, Language language) => BillingMessages.Money(amount.Tiyin / 100, language);

    private static string ReasonKey(UnappliedReason reason) => reason switch
    {
        UnappliedReason.InvoicePaid => "owner.wlcm_reason.invoice_paid",
        UnappliedReason.InvoiceCancelled => "owner.wlcm_reason.invoice_cancelled",
        UnappliedReason.AmountMismatch => "owner.wlcm_reason.amount_mismatch",
        UnappliedReason.SecondPayment => "owner.wlcm_reason.second_payment",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private static (string Name, string Value)[] ReasonValues(UnappliedReason reason, Invoice invoice, long orderAmount, Language language) => reason switch
    {
        UnappliedReason.InvoicePaid when invoice.PaidAt is { } paidAt => [("date", BillingMessages.Due(paidAt))],
        UnappliedReason.InvoicePaid => [("date", "—")],
        UnappliedReason.AmountMismatch => [("expected", BillingMessages.Money(orderAmount, language))],
        _ => [],
    };
}
