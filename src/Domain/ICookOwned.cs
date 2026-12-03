namespace Oshpazim.Domain;

/// <summary>A row that belongs to exactly one cook (tenant). Its table has a NOT NULL cook_id.</summary>
public interface ICookOwned
{
    long CookId { get; set; }
}
