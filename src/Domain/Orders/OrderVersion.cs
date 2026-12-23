using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Preppa.Domain.Orders;

/// <summary>
/// A short hash of everything an edit of an order can change: its state, the way it is handed over, address, delivery fee,
/// payment method, comment and lines. A form keeps the one it was opened with and sends it back, so an edit made on an older
/// picture of the order is refused (<c>order_changed</c>) instead of silently writing over somebody else's change. Computed
/// here only, never stored.
/// </summary>
public static class OrderVersion
{
    private const int Length = 16;

    public static string Of(Order order, IEnumerable<(long MenuItemId, int Qty)> lines)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(lines);

        // The comment is what people type, so it comes last: nothing in it can look like another field.
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"{(int)order.Status}|{(int)order.Fulfillment}|{order.AddressId}|{order.DeliveryFee}|{(int)order.PaymentMethod}|")
            .AppendJoin(',', lines.OrderBy(line => line.MenuItemId).Select(line => string.Create(CultureInfo.InvariantCulture, $"{line.MenuItemId}x{line.Qty}")))
            .Append('|')
            .Append(order.Comment);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..Length];
    }
}
