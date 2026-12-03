namespace Oshpazim.Api.Auth;

/// <summary>Values of the <see cref="AuthClaims.Role"/> claim.</summary>
public static class Roles
{
    /// <summary>Mini App: every signed-in user, in the cook's app they opened.</summary>
    public const string Customer = "customer";

    /// <summary>Mini App: the owner of the cook whose bot the app was opened from.</summary>
    public const string Cook = "cook";

    /// <summary>Admin panel: platform support.</summary>
    public const string Support = "support";

    /// <summary>Admin panel: platform owner.</summary>
    public const string Owner = "owner";
}
