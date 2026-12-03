namespace Oshpazim.Domain.Cooks;

/// <summary>A delivery point (office). Fees are whole so'm.</summary>
public sealed class Office : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Name { get; set; }

    public string? Address { get; set; }

    public double? Lat { get; set; }

    public double? Lng { get; set; }

    public string? FloorNote { get; set; }

    public string? ContactName { get; set; }

    public string? ContactPhone { get; set; }

    public long DeliveryFee { get; set; }

    public bool Active { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
