namespace Preppa.Domain.Cooks;

/// <summary>
/// How a cook's site did on one Tashkent day (21-qadam): numbers only, nothing about who came. Anybody can add to them, so
/// they are an estimate and no money hangs on them.
/// </summary>
public sealed class CookSiteDay : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Browser windows in which a person touched the page.</summary>
    public int Visits { get; set; }

    /// <summary>Carts taken to Telegram: the button was tapped.</summary>
    public int Carts { get; set; }

    /// <summary>Of these, the ones the Mini App opened.</summary>
    public int CartsOpened { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
