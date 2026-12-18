using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// A WLCM payment webhook body as WLCM signs it: lowercase hex HMAC-SHA256 with the webhook secret over
/// <c>{order_id}:{payment_id}:{state}:{timestamp}</c>, a null <c>payment_id</c> written <c>None</c> (Python's str()).
/// </summary>
internal static class WlcmWebhookSigner
{
    public static string PaymentBody(
        long orderId,
        long? paymentId,
        int state,
        string? externalId = null,
        long? amountSom = null,
        string? provider = "click",
        string secret = TestSettings.WlcmWebhookSecret,
        long? timestamp = null)
    {
        var ts = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var message = string.Join(
            ':',
            orderId.ToString(CultureInfo.InvariantCulture),
            paymentId?.ToString(CultureInfo.InvariantCulture) ?? "None",
            state.ToString(CultureInfo.InvariantCulture),
            ts.ToString(CultureInfo.InvariantCulture));
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(message)));
        return new JsonObject
        {
            ["external_id"] = externalId,
            ["order_id"] = orderId,
            ["payment_id"] = paymentId,
            ["amount"] = amountSom,
            ["state"] = state,
            ["provider"] = provider,
            ["timestamp"] = ts,
            ["signature"] = signature,
        }.ToJsonString();
    }
}
