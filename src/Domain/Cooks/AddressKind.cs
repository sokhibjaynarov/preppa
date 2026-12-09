namespace Oshpazim.Domain.Cooks;

public enum AddressKind
{
    /// <summary>The cook's address (a building): linked to groups; the delivery fee comes from the cook's terms (19-qadam).</summary>
    Shared,

    /// <summary>A customer's own address (home, work), at one cook only.</summary>
    Personal,
}
