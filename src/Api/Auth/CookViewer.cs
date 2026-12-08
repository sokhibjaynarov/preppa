using Oshpazim.Api.Admin;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Auth;

/// <summary>
/// Who reads a cook panel answer (step 14 plan decision 4): the cook, or an admin acting as the cook ("Oshpaz nomidan
/// kirish", a token with <see cref="AuthClaims.Impersonation"/>). An admin never sees a personal address (support and the
/// owner see only how many there are, SPEC "Manzillar va xarita"); a support admin sees phones masked like everywhere else
/// (<see cref="PhoneMask"/>), the owner whole. Every cook DTO with a personal address or a phone is built through this
/// (<c>AddressView.ForCook</c>, <c>CookAddressView</c>, <see cref="Phone"/>). Outside a request (bot messages, jobs) it is
/// the cook.
/// </summary>
public sealed class CookViewer(IHttpContextAccessor accessor)
{
    /// <summary>An admin acting as the cook: personal addresses show no field (<c>hidden = true</c>).</summary>
    public bool HidesPersonalAddresses =>
        accessor.HttpContext?.User.HasClaim(claim => claim.Type == AuthClaims.Impersonation) == true;

    /// <summary>
    /// An admin acting as the cook who is not the owner: phones are masked. A session whose role claim is missing or
    /// unknown masks too (revalidation refuses such a token anyway).
    /// </summary>
    public bool MasksPhones =>
        HidesPersonalAddresses
        && !(AdminTokenRevalidation.TryParseRole(accessor.HttpContext!.User.FindFirst(AuthClaims.ImpersonationRole)?.Value, out var role)
            && role == AdminRole.Owner);

    /// <summary>A customer's or contact person's phone as this viewer may see it.</summary>
    public string? Phone(string? phone) => phone is not null && MasksPhones ? PhoneMask.Mask(phone) : phone;

    /// <summary>
    /// The cook's own card number as this viewer may see it: a support admin gets "8600 **** **** 0007" (enough to tell
    /// cards apart, like the billing audit), the cook and the owner the whole number.
    /// </summary>
    public string? CardNumber(string? number) => number is not null && MasksPhones ? MaskCard(number) : number;

    public Customers.PaymentCardResponse? Card(Customers.PaymentCardResponse? card) =>
        card is null ? null : card with { Number = CardNumber(card.Number)! };

    private static string MaskCard(string number)
    {
        var digits = new string([.. number.Where(char.IsAsciiDigit)]);
        return digits.Length >= 8 ? $"{digits[..4]} **** **** {digits[^4..]}" : "****";
    }
}
