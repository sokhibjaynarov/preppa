using Microsoft.EntityFrameworkCore;
using Preppa.Domain.Cooks;
using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Infrastructure.Orders;

/// <summary>
/// Where an order goes and what that costs, for a new order and a change: the address it may go to, the fee by the cook's
/// terms, and both written on the order.
/// </summary>
internal static class OrderDelivery
{
    /// <summary>
    /// An active address of this cook the order may go to: the customer's own personal address, or a shared one (for
    /// the customer: their default or one of <paramref name="allowedShared"/>; for the cook, null: any). Anything else,
    /// another customer's or cook's included, is "not found" (SPEC "Mijoz manzili qanday tanlanadi").
    /// </summary>
    public static async Task<Address?> FindAllowedAddressAsync(
        PreppaDbContext db, long addressId, CookCustomer customer, IReadOnlySet<long>? allowedShared, CancellationToken cancellationToken)
    {
        var address = await db.Addresses.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == addressId && row.Active, cancellationToken);
        return address switch
        {
            null => null,
            { Kind: AddressKind.Personal } when address.CookCustomerId == customer.Id => address,
            { Kind: AddressKind.Shared } when allowedShared is null
                || allowedShared.Contains(address.Id)
                || customer.DefaultAddressId == address.Id => address,
            _ => null,
        };
    }

    public sealed record Delivery(DeliveryQuote Quote, DeliveryTerms Terms);

    /// <summary>
    /// The fee from the cook's terms (<see cref="DeliveryRules.Quote"/>, 19-qadam). The distance is from the kitchen to the
    /// address point, rounded to 0.1 km; kept on the order only when the terms use it.
    /// </summary>
    public static Delivery Quote(
        DeliveryTerms terms, bool pickup, double? lat, double? lng, IReadOnlyList<OrderLine> lines, Dictionary<long, long> prices, long? manualFee)
    {
        var km = DeliveryRules.UsesDistance(terms) ? DeliveryRules.DistanceKm(terms, lat, lng) : null;
        var subtotal = lines.Sum(line => line.Qty * prices[line.MenuItemId]);
        var request = new DeliveryRequest(pickup, km, subtotal, DeliveryRules.Portions(lines.Select(line => line.Qty)), manualFee);
        return new Delivery(DeliveryRules.Quote(terms, request), terms);
    }

    /// <summary>The cook's terms as they are now; a missing row is fixed 0.</summary>
    public static async Task<DeliveryTerms> TermsAsync(PreppaDbContext db, CancellationToken cancellationToken) =>
        await db.DeliveryTerms.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? DeliveryTerms.Default(OrderLocks.CookId(db));

    public static OrderError? Refusal(DeliveryQuote quote) => quote.Kind switch
    {
        DeliveryQuoteKind.Outside => OrderError.OutsideRadius,
        DeliveryQuoteKind.NeedsPoint => OrderError.DeliveryPointRequired,
        DeliveryQuoteKind.PickupUnavailable => OrderError.PickupUnavailable,
        _ => null,
    };

    /// <summary>
    /// Writes the quote on the order. A new address replaces the address and its copy; pickup clears the address and
    /// copies the cook's pickup place (public, so a shared kind) into the snapshot that lists and messages read.
    /// </summary>
    public static void SetDelivery(Order order, Delivery delivery, Address? address)
    {
        var quote = delivery.Quote;
        order.Fulfillment = quote.Fulfillment;
        order.DeliveryFee = quote.Fee;
        order.DeliveryKm = quote.DistanceKm;
        order.CustomerPaysDriver = quote.CustomerPaysDriver;
        if (quote.Fulfillment == OrderFulfillment.Pickup)
        {
            order.AddressId = null;
            order.AddressSnapshot = PickupSnapshot(delivery.Terms).ToJson();
        }
        else
        {
            order.ReadyAt = null;
            if (address is not null)
            {
                order.AddressId = address.Id;
                order.AddressSnapshot = AddressSnapshot.From(address).ToJson();
            }
        }
    }

    /// <summary>The cook's pickup place as an order's address copy.</summary>
    private static AddressSnapshot PickupSnapshot(DeliveryTerms terms) =>
        new(AddressKind.Shared, terms.PickupText ?? "", terms.PickupLat, terms.PickupLng, null, null, null, null, terms.PickupLandmark, terms.PickupNote, null, null);
}
