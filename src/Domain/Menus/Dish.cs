namespace Preppa.Domain.Menus;

/// <summary>A catalog dish, entered once and reused in daily menus. Price is whole so'm.</summary>
public sealed class Dish : ICookOwned
{
    /// <summary>Dishes per cook at most, archived ones aside.</summary>
    public const int MaxActivePerCook = 500;

    /// <summary>Dishes per cook at most, archived ones included (they are never deleted).</summary>
    public const int MaxPerCook = 2500;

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

    /// <summary>The creating request's id: a repeated "save" changes the first dish instead of making a second one.</summary>
    public Guid? ClientRequestId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
