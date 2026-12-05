using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;

namespace Oshpazim.Api.Tests.Auth;

/// <summary>
/// The four policies against tokens validated by the API's own JwtBearer settings.
/// Endpoint-level checks arrive with the endpoints that use each policy.
/// </summary>
public sealed class PolicyTests(ApiPostgresFixture fixture)
{
    public enum TokenKind
    {
        MiniAppCustomer,
        MiniAppCook,
        Support,
        Owner,
        MiniAppCustomerWithoutCookId,
        MiniAppClaimingOwner,
        AdminClaimingCook,
        Impersonation,
    }

    private static readonly string[] AllPolicies = [Policies.Customer, Policies.Cook, Policies.Admin, Policies.Owner];

    [Theory]
    [InlineData(TokenKind.MiniAppCustomer, Policies.Customer)]
    [InlineData(TokenKind.MiniAppCook, Policies.Customer, Policies.Cook)]
    [InlineData(TokenKind.Support, Policies.Admin)]
    [InlineData(TokenKind.Owner, Policies.Admin, Policies.Owner)]
    [InlineData(TokenKind.MiniAppCustomerWithoutCookId)]
    [InlineData(TokenKind.MiniAppClaimingOwner)]
    [InlineData(TokenKind.AdminClaimingCook)]
    [InlineData(TokenKind.Impersonation, Policies.Cook)]
    public async Task Policies_GrantExactlyTheSpecPermissions(TokenKind kind, params string[] granted)
    {
        var user = await AuthenticateAsync(CreateToken(kind));
        var authorization = fixture.Services.GetRequiredService<IAuthorizationService>();

        foreach (var policy in AllPolicies)
        {
            var result = await authorization.AuthorizeAsync(user, policy);
            Assert.True(result.Succeeded == granted.Contains(policy), $"{kind}: policy {policy} succeeded = {result.Succeeded}");
        }
    }

    private string CreateToken(TokenKind kind)
    {
        var issuer = fixture.Services.GetRequiredService<JwtIssuer>();
        return kind switch
        {
            TokenKind.MiniAppCustomer => issuer.IssueMiniApp(1, 2, 3, 4, [Roles.Customer]).Token,
            TokenKind.MiniAppCook => issuer.IssueMiniApp(1, 2, 3, 4, [Roles.Customer, Roles.Cook]).Token,
            TokenKind.Support => issuer.IssueAdmin(1, 2, Roles.Support).Token,
            TokenKind.Owner => issuer.IssueAdmin(1, 2, Roles.Owner).Token,
            TokenKind.MiniAppCustomerWithoutCookId => TestTokens.Sign(WithoutCookId(TestTokens.MiniAppClaims("customer", "cook"))),
            TokenKind.MiniAppClaimingOwner => TestTokens.Sign(TestTokens.MiniAppClaims("owner", "support")),
            TokenKind.AdminClaimingCook => TestTokens.Sign(TestTokens.MiniAppClaims("customer", "cook"), audience: "admin"),

            // An admin acting as cook 3 (step 14): the cook panel only, never a customer or an admin session.
            TokenKind.Impersonation => issuer.IssueImpersonation(1, 2, Oshpazim.Domain.Users.AdminRole.Owner, 3, 4, 5, canWrite: true, DateTimeOffset.UtcNow.AddMinutes(30)).Token,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static Dictionary<string, object> WithoutCookId(Dictionary<string, object> claims)
    {
        claims.Remove("cook_id");
        return claims;
    }

    /// <summary>Validates the token exactly as the API's JwtBearer handler does.</summary>
    private async Task<ClaimsPrincipal> AuthenticateAsync(string token)
    {
        var options = fixture.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        var result = await Assert.Single(options.TokenHandlers).ValidateTokenAsync(token, options.TokenValidationParameters);

        Assert.True(result.IsValid, result.Exception?.GetType().Name);
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }
}
