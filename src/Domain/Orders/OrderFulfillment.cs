namespace Oshpazim.Domain.Orders;

/// <summary>How an order reaches the customer (19-qadam).</summary>
public enum OrderFulfillment
{
    /// <summary>The cook (or a courier) brings it to the address; the fee is in the total.</summary>
    Delivery,

    /// <summary>The cook sends it by taxi; the customer pays the driver unless a free condition was met.</summary>
    Taxi,

    /// <summary>The customer picks it up: no address, no fee.</summary>
    Pickup,
}
