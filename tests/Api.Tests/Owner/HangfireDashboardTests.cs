using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Admin;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Users;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Owner;

/// <summary>
/// The Hangfire dashboard is the owner's only (SPEC "Texnik monitoring"): a 15-minute cookie for its path alone,
/// SameSite=Strict, Secure, HttpOnly, accepted only while its user is still an owner, and never usable as a bearer.
/// </summary>
[Collection(HangfireGlobalState.Name)]
public sealed class HangfireDashboardTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Session_OwnerGetsAStrictShortCookieForTheDashboardPathOnly()
    {
        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));

        using var response = await owner.PostAsync("/api/admin/hangfire-session", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.StartsWith(HangfireDashboard.CookieName + "=", cookie);
        Assert.Contains("path=/api/admin/hangfire;", cookie + ";");
        Assert.Contains("max-age=900", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("httponly", cookie);
    }

    [Fact]
    public async Task Session_SupportAndMiniAppForbidden()
    {
        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var cook = await ApiSeed.SeedCookAsync(Services);
        using var miniApp = Deadlines.DeadlineWorld.CookClient(fixture, cook);

        Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsync("/api/admin/hangfire-session", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await miniApp.PostAsync("/api/admin/hangfire-session", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Cookie_ValidOnlyForAStillOwner_NotExpired_NotAnotherAudience()
    {
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        var support = await SilentAdminAsync(Services, AdminRole.Support);
        var issuer = Services.GetRequiredService<JwtIssuer>();
        var ownerCookie = issuer.IssueHangfire(owner.UserId, owner.TelegramId, HangfireDashboard.Lifetime).Token;
        var supportUserCookie = issuer.IssueHangfire(support.UserId, support.TelegramId, HangfireDashboard.Lifetime).Token;
        var adminBearer = issuer.IssueAdmin(owner.UserId, owner.TelegramId, Roles.Owner).Token;
        var expired = TestTokens.Sign(
            new Dictionary<string, object> { ["sub"] = owner.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture), ["role"] = "owner" },
            audience: Audiences.Hangfire,
            issuedAt: DateTimeOffset.UtcNow.AddHours(-1),
            lifetime: TimeSpan.FromMinutes(15));

        Assert.True(await IsOwnerAsync(ownerCookie));
        Assert.False(await IsOwnerAsync(null));
        Assert.False(await IsOwnerAsync(supportUserCookie));
        Assert.False(await IsOwnerAsync(adminBearer));
        Assert.False(await IsOwnerAsync(expired));

        // The cookie's token is no bearer token for the API.
        using var client = fixture.CreateClient(ownerCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/dashboard", Ct)).StatusCode);
    }

    // The pages themselves, through the real pipeline: the dashboard cookie alone (no bearer) opens them, and the
    // API's fallback policy (a bearer JWT on every endpoint) must not stand in front of the dashboard.
    [Fact]
    public async Task Dashboard_OpensWithTheOwnerCookieAlone()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Jobs:Enabled"] = "true", ["Jobs:RunServer"] = "false" });
        var services = factory.Services;
        var owner = await SilentAdminAsync(services, AdminRole.Owner);
        var support = await SilentAdminAsync(services, AdminRole.Support);
        var issuer = services.GetRequiredService<JwtIssuer>();

        string cookie;
        using (var panel = factory.CreateClient())
        {
            panel.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", AdminToken(services, owner, AdminRole.Owner));
            using var session = await panel.PostAsync("/api/admin/hangfire-session", null, Ct);
            Assert.Equal(HttpStatusCode.NoContent, session.StatusCode);
            cookie = Assert.Single(session.Headers.GetValues("Set-Cookie")).Split(';')[0];
        }

        using var browser = factory.CreateClient();
        foreach (var page in new[] { HangfireDashboard.Path, HangfireDashboard.Path + "/recurring" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page);
            request.Headers.Add("Cookie", cookie);
            using var response = await browser.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var html = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains("Preppa jobs", html);

            // Hangfire's own script and style files carry a version in their name and a year of Expires: they stay cached.
            var script = System.Text.RegularExpressions.Regex.Match(html, "src=\"(/api/admin/hangfire/js[^\"]*)\"").Groups[1].Value;
            using var fileRequest = new HttpRequestMessage(HttpMethod.Get, script);
            fileRequest.Headers.Add("Cookie", cookie);
            using var file = await browser.SendAsync(fileRequest, Ct);
            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
            Assert.True(file.Content.Headers.Expires > DateTimeOffset.UtcNow.AddDays(300), $"{script}: {file.Content.Headers.Expires}");
            Assert.Null(file.Headers.CacheControl);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(HangfireDashboard.Path, Ct)).StatusCode);
        var supportCookie = issuer.IssueHangfire(support.UserId, support.TelegramId, HangfireDashboard.Lifetime).Token;
        using var supportRequest = new HttpRequestMessage(HttpMethod.Get, HangfireDashboard.Path);
        supportRequest.Headers.Add("Cookie", $"{HangfireDashboard.CookieName}={supportCookie}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SendAsync(supportRequest, Ct)).StatusCode);
    }

    private async Task<bool> IsOwnerAsync(string? cookie)
    {
        await using var scope = Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (cookie is not null)
        {
            context.Request.Headers.Cookie = $"{HangfireDashboard.CookieName}={cookie}";
        }

        return await HangfireDashboard.IsOwnerAsync(context);
    }
}
