namespace Oshpazim.Domain.Cooks;

public enum AddressKind
{
    /// <summary>The cook's address (an office, a building): linked to groups, threshold bonuses.</summary>
    Shared,

    /// <summary>A customer's own address (home, work), at one cook only.</summary>
    Personal,
}
