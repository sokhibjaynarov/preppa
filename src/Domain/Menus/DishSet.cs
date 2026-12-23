namespace Preppa.Domain.Menus;

/// <summary>
/// A catalog set (step 17): several dishes for one price, e.g. plov, salad, bread and tea. Archived, never deleted:
/// menu rows point at it. Its savings (sum of the dishes' prices − the set price) are computed, never stored.
/// </summary>
public sealed class DishSet : ICookOwned
{
    public const int MaxName = 80;
    public const int MaxDescription = 200;
    public const int MaxKinds = 10;
    public const int MaxQty = 9;

    /// <summary>Sets per cook at most, archived ones aside.</summary>
    public const int MaxActivePerCook = 200;

    /// <summary>Sets per cook at most, archived ones included (they are never deleted).</summary>
    public const int MaxPerCook = 1000;

    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Whole so'm, at least 1.</summary>
    public long Price { get; set; }

    /// <summary>Cloudflare R2 object key of the photo.</summary>
    public string? PhotoKey { get; set; }

    /// <summary>Default portion limit of the set itself on a daily menu; null means unlimited.</summary>
    public int? DefaultLimit { get; set; }

    public bool Archived { get; set; }

    /// <summary>The creating request's id: a repeated "save" changes the first set instead of making a second one.</summary>
    public Guid? ClientRequestId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
