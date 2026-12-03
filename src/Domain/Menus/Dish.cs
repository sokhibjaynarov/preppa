namespace Oshpazim.Domain.Menus;

/// <summary>A catalog dish, entered once and reused in daily menus. Price is whole so'm.</summary>
public sealed class Dish : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DishCategory Category { get; set; }

    public long Price { get; set; }

    /// <summary>Cloudflare R2 object key of the photo.</summary>
    public string? PhotoKey { get; set; }

    /// <summary>Default portion limit for a daily menu; null means unlimited.</summary>
    public int? DefaultLimit { get; set; }

    public bool Archived { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
