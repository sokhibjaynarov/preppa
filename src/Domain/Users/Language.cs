namespace Oshpazim.Domain.Users;

public enum Language
{
    Uz,
    Ru,

    /// <summary>English (step 18): only when picked explicitly; a Telegram <c>en</c> still maps to Uzbek.</summary>
    En,
}
