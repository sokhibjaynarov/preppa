using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Debts;

/// <summary>
/// The debt texts a customer gets from the cook's bot (step 10): the Friday reminder and the cook's "Hisob-kitob".
/// Every amount is <see cref="Infrastructure.Orders.CustomerDebt.Total"/> (what the customer's "Qarzim" shows), money
/// as "35 000"; the card line comes from the cook's <c>payment_details</c>.
/// </summary>
public sealed class DebtMessages(BotTexts texts)
{
    public Task<string> ReminderAsync(long cookId, string cookName, string? paymentDetails, long amount, Language language, CancellationToken cancellationToken) =>
        TextAsync("bot.debt_reminder", cookId, cookName, paymentDetails, amount, language, cancellationToken);

    internal async Task<string> TextAsync(
        string key, long cookId, string cookName, string? paymentDetails, long amount, Language language, CancellationToken cancellationToken,
        params (string Name, string Value)[] more)
    {
        var card = CardNumber(paymentDetails) is { } number
            ? await texts.GetAsync("bot.debt.card", language, cookId, cancellationToken, ("card", number))
            : "";
        (string, string)[] values = [("cook", cookName), ("amount", DeadlineSummary.Format(amount)), ("card", card), .. more];
        return await texts.GetAsync(key, language, cookId, cancellationToken, values);
    }

    /// <summary>The card number of <c>payment_details</c> (<c>{card_number, card_holder}</c>), or null.</summary>
    public static string? CardNumber(string? paymentDetails)
    {
        if (string.IsNullOrWhiteSpace(paymentDetails))
        {
            return null;
        }

        using var json = JsonDocument.Parse(paymentDetails);
        return json.RootElement.TryGetProperty("card_number", out var number) && number.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(number.GetString())
            ? number.GetString()!.Trim()
            : null;
    }

    /// <summary>
    /// Claims the notice (<c>INSERT … ON CONFLICT DO NOTHING</c> on the unique customer/kind/key) in the caller's
    /// transaction; false: it was already sent (or is being sent by a parallel transaction that will commit it).
    /// </summary>
    public static async Task<bool> ClaimAsync(
        OshpazimDbContext db, long cookId, long cookCustomerId, DebtNoticeKind kind, string key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var kindText = kind switch
        {
            DebtNoticeKind.Weekly => "weekly",
            DebtNoticeKind.Statement => "statement",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO debt_notices (cook_id, cook_customer_id, kind, notice_key, created_at)
            VALUES ({cookId}, {cookCustomerId}, {kindText}, {key}, {now})
            ON CONFLICT (cook_customer_id, kind, notice_key) DO NOTHING
            """,
            cancellationToken);
        return inserted == 1;
    }
}
