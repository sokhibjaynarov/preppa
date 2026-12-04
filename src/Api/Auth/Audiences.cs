namespace Oshpazim.Api.Auth;

/// <summary>JWT <c>aud</c> values: which client a token was issued to.</summary>
public static class Audiences
{
    public const string MiniApp = "miniapp";

    public const string Admin = "admin";

    /// <summary>The owner's Hangfire dashboard cookie; never accepted as a bearer token.</summary>
    public const string Hangfire = "hangfire";
}
