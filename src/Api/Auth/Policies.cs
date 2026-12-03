using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Oshpazim.Api.Auth;

/// <summary>
/// Authorization policies, mapped to the SPEC "Ruxsatlar" table. Each policy also pins the token audience,
/// so a Mini App token never passes an admin policy and the other way round.
/// Every endpoint without an explicit policy still requires a valid token (the fallback policy);
/// anonymous endpoints opt out with <c>AllowAnonymous()</c>.
/// </summary>
public static class Policies
{
    /// <summary>
    /// A customer in one cook's Mini App; <c>cook_id</c> is the tenant.
    /// Row "Buyurtma berish": Mijoz — Ha.
    /// </summary>
    public const string Customer = "Customer";

    /// <summary>
    /// The cook in their own bot's Mini App; <c>cook_id</c> is the tenant.
    /// Rows "Oshpaz ma'lumotlari (menyu, ofis, mijozlar)": Oshpaz — O'ziniki; "Yetkazish ro'yxati": Oshpaz — Ha;
    /// "Buyurtma berish": Oshpaz — Mijoz nomidan.
    /// </summary>
    public const string Cook = "Cook";

    /// <summary>
    /// Support or owner in the admin panel. Rows "Barcha oshpazlar va statistika": Support, Owner — Ha;
    /// "Oshpaz ma'lumotlari", "Yetkazish ro'yxati": Support — Ko'rish (writes also require <see cref="Owner"/>).
    /// </summary>
    public const string Admin = "Admin";

    /// <summary>
    /// Owner only. Rows "Billing, bloklash, xabarnoma" and "Sozlamalar va adminlar": Owner — Ha;
    /// "Oshpaz nomidan kirish": Owner — Ha, Support — Faqat ko'rish.
    /// </summary>
    public const string Owner = "Owner";

    internal static AuthorizationBuilder AddOshpazimPolicies(this AuthorizationBuilder builder) => builder
        .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
        .AddPolicy(Customer, policy => policy
            .RequireClaim(JwtRegisteredClaimNames.Aud, Audiences.MiniApp)
            .RequireRole(Roles.Customer)
            .RequireClaim(AuthClaims.CookId))
        .AddPolicy(Cook, policy => policy
            .RequireClaim(JwtRegisteredClaimNames.Aud, Audiences.MiniApp)
            .RequireRole(Roles.Cook)
            .RequireClaim(AuthClaims.CookId))
        .AddPolicy(Admin, policy => policy
            .RequireClaim(JwtRegisteredClaimNames.Aud, Audiences.Admin)
            .RequireRole(Roles.Owner, Roles.Support))
        .AddPolicy(Owner, policy => policy
            .RequireClaim(JwtRegisteredClaimNames.Aud, Audiences.Admin)
            .RequireRole(Roles.Owner));
}
