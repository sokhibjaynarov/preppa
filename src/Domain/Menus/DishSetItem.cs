namespace Oshpazim.Domain.Menus;

/// <summary>One dish of a catalog set and how many of it (1–9) the set holds.</summary>
public sealed class DishSetItem : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long SetId { get; set; }

    public long DishId { get; set; }

    public int Qty { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
