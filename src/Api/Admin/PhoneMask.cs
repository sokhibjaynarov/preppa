using System.Security.Claims;
using Oshpazim.Api.Auth;

namespace Oshpazim.Api.Admin;

/// <summary>
/// "Support telefon raqamlarni qisman ko'radi (+998 90 *** ** 12), owner to'liq ko'radi" (SPEC "Boshqa qoidalar").
/// Every admin answer and owner-bot reply that carries a phone goes through here.
/// </summary>
public static class PhoneMask
{
    /// <summary>The phone as the viewer may see it: whole for the owner, masked for support.</summary>
    public static string? ForViewer(string? phone, bool isOwner) => phone is null || isOwner ? phone : Mask(phone);

    public static bool IsOwner(ClaimsPrincipal user) => user.IsInRole(Roles.Owner);

    /// <summary>
    /// <c>+998901234512</c> → <c>+998 90 *** ** 12</c>. Other numbers keep their first 4 and last 2 characters.
    /// </summary>
    public static string Mask(string phone)
    {
        if (phone.Length == 13 && phone.StartsWith("+998", StringComparison.Ordinal))
        {
            return $"+998 {phone[4..6]} *** ** {phone[^2..]}";
        }

        return phone.Length <= 6 ? new string('*', phone.Length) : phone[..4] + new string('*', phone.Length - 6) + phone[^2..];
    }
}
