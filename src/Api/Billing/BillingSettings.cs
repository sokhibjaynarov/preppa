using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Billing;

/// <summary>The platform's billing card (what a cook pays to).</summary>
public sealed record PlatformPaymentDetails(string CardNumber, string? CardHolder);

/// <summary>
/// The billing settings (plan decisions 5, 10): <c>invoice_due_days</c> (a JSON number, default
/// <see cref="BillingRules.DefaultDueDays"/>) and <c>platform_payment_details</c> (<c>{card_number, card_holder}</c>, the
/// same shape as <c>cooks.payment_details</c>; entered by the owner, never in code).
/// </summary>
public static class BillingSettings
{
    public const string DueDaysKey = "invoice_due_days";

    public const string PaymentDetailsKey = "platform_payment_details";

    public static async Task<int> DueDaysAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var value = await ValueAsync(db, DueDaysKey, cancellationToken);
        return value is not null
            && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            && days is >= 1 and <= BillingRules.MaxDueDays
            ? days
            : BillingRules.DefaultDueDays;
    }

    /// <summary>The card of <c>payment_details</c> (<c>{card_number, card_holder}</c>): "8600 … (Holder)", or null.</summary>
    public static string? CardLine(string? paymentDetails)
    {
        if (string.IsNullOrWhiteSpace(paymentDetails))
        {
            return null;
        }

        using var json = System.Text.Json.JsonDocument.Parse(paymentDetails);
        var number = CardText(json.RootElement, "card_number");
        var holder = CardText(json.RootElement, "card_holder");
        return number is null ? null : holder is null ? number : $"{number} ({holder})";
    }

    private static string? CardText(System.Text.Json.JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    /// <summary>The raw JSON (for <see cref="CardLine"/>), or null.</summary>
    public static Task<string?> PaymentDetailsJsonAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        ValueAsync(db, PaymentDetailsKey, cancellationToken);

    public static async Task<PlatformPaymentDetails?> PaymentDetailsAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var json = await PaymentDetailsJsonAsync(db, cancellationToken);
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var number = root.TryGetProperty("card_number", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var holder = root.TryGetProperty("card_holder", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            return string.IsNullOrWhiteSpace(number) ? null : new PlatformPaymentDetails(number, string.IsNullOrWhiteSpace(holder) ? null : holder);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task SetAsync(OshpazimDbContext db, string key, string json, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO settings (key, value) VALUES ({key}, {json}::jsonb) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
            cancellationToken);

    private static Task<string?> ValueAsync(OshpazimDbContext db, string key, CancellationToken cancellationToken) =>
        db.Settings.AsNoTracking().Where(setting => setting.Key == key).Select(setting => (string?)setting.Value).SingleOrDefaultAsync(cancellationToken);
}
