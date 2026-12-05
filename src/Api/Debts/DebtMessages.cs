using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Orders;
using Oshpazim.Infrastructure.Orders;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Debts;

/// <summary>One line of a statement: an unpaid order's menu date and what is left on it.</summary>
public sealed record DebtLine(DateOnly Date, long Amount);

/// <summary>
/// The debt texts a customer gets from the cook's bot (step 10): the Friday reminder and the cook's "Hisob-kitob".
/// Every amount is <see cref="Infrastructure.Orders.CustomerDebt.Total"/> (what the customer's "Qarzim" shows), money
/// as "35 000"; the card line comes from the cook's <c>payment_details</c>.
/// </summary>
public sealed class DebtMessages(BotTexts texts)
{
    /// <summary>Telegram's message limit (characters).</summary>
    public const int TelegramLimit = 4096;

    /// <summary>Order lines a statement lists; the rest are counted ("va yana N ta buyurtma").</summary>
    public const int MaxLines = 15;

    /// <summary>The Friday reminder: the short form of the statement (total and card only).</summary>
    public Task<string> ReminderAsync(long cookId, string cookName, string? paymentDetails, long amount, Language language, CancellationToken cancellationToken) =>
        TextAsync("bot.debt_reminder", cookId, cookName, paymentDetails, amount, language, cancellationToken);

    /// <summary>The "Hisob-kitob": the total, up to <see cref="MaxLines"/> order lines (oldest first) and the card.</summary>
    public async Task<string> StatementAsync(
        long cookId, string cookName, string? paymentDetails, long amount, IReadOnlyList<DebtLine> lines, Language language,
        CancellationToken cancellationToken)
    {
        var rows = new List<string>();
        foreach (var line in lines.Take(MaxLines))
        {
            rows.Add(await texts.GetAsync(
                "bot.debt.order_line", language, cookId, cancellationToken,
                ("date", CookNotifications.Date(line.Date)), ("amount", DeadlineSummary.Format(line.Amount))));
        }

        if (lines.Count > MaxLines)
        {
            rows.Add(await texts.GetAsync(
                "bot.debt.more", language, cookId, cancellationToken,
                ("count", (lines.Count - MaxLines).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        var orders = rows.Count == 0 ? "" : string.Join('\n', rows);
        return await TextAsync("bot.debt_statement", cookId, cookName, paymentDetails, amount, language, cancellationToken, ("orders", orders));
    }

    /// <summary>
    /// The statement's lines: every charged order with something left (<see cref="CustomerPayments.UnpaidOrdersAsync"/>),
    /// then credit orders whose menu has not closed yet (their full total); together they make up the debt.
    /// </summary>
    public static async Task<List<DebtLine>> LinesAsync(OshpazimDbContext db, long cookCustomerId, CancellationToken cancellationToken)
    {
        var unpaid = await CustomerPayments.UnpaidOrdersAsync(db, cookCustomerId, cancellationToken);
        var ledger = db.LedgerEntries;
        var open = await db.Orders.AsNoTracking()
            .Where(order => order.CookCustomerId == cookCustomerId && order.PaymentMethod == OrderPaymentMethod.Credit
                && order.Status != OrderStatus.Cancelled && order.Status != OrderStatus.Delivered
                && !ledger.Any(entry => entry.OrderId == order.Id))
            .Join(db.DailyMenus, order => order.MenuId, menu => menu.Id, (order, menu) => new { order.Id, menu.Date, order.Total })
            .OrderBy(row => row.Date).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return
        [
            .. unpaid.Select(order => new DebtLine(order.MenuDate, order.Remaining)),
            .. open.Select(order => new DebtLine(order.Date, order.Total)),
        ];
    }

    internal async Task<string> TextAsync(
        string key, long cookId, string cookName, string? paymentDetails, long amount, Language language, CancellationToken cancellationToken,
        params (string Name, string Value)[] more)
    {
        var card = CardLine(paymentDetails) is { } number
            ? await texts.GetAsync("bot.debt.card", language, cookId, cancellationToken, ("card", number))
            : "";
        (string, string)[] values = [("cook", cookName), ("amount", DeadlineSummary.Format(amount)), ("card", card), .. more];
        var text = await texts.GetAsync(key, language, cookId, cancellationToken, values);
        return text.Length <= TelegramLimit ? text : text[..(TelegramLimit - 1)] + "…";
    }

    /// <summary>The card of <c>payment_details</c> (<c>{card_number, card_holder}</c>): "8600 … (Holder)", or null.</summary>
    public static string? CardLine(string? paymentDetails)
    {
        if (string.IsNullOrWhiteSpace(paymentDetails))
        {
            return null;
        }

        using var json = JsonDocument.Parse(paymentDetails);
        var number = Text(json.RootElement, "card_number");
        var holder = Text(json.RootElement, "card_holder");
        return number is null ? null : holder is null ? number : $"{number} ({holder})";
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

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
