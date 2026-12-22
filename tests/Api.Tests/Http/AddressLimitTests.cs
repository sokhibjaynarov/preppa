using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;

namespace Preppa.Api.Tests.Http;

/// <summary>
/// The anonymous endpoints are limited per visitor address (SPEC "Boshqa qoidalar"), and the address is what the proxy
/// in front of the API says, never what the visitor says. The database is unreachable: nothing here gets that far.
/// </summary>
public sealed class AddressLimitTests
{
    private const string PeerHeader = "X-Test-Peer";

    /// <summary>Caddy in the compose network.</summary>
    private const string Caddy = "172.18.0.5";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachVisitor_HasTheirOwnLimit()
    {
        await using var factory = Host(("AddressLimits:AdminSignIn", "2"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "203.0.113.10"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "203.0.113.10"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AdminSignInAsync(client, Caddy, "203.0.113.10"));

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "203.0.113.11"));
    }

    /// <summary>Only a peer in a private network (our proxy) may name the visitor; anyone else is the visitor.</summary>
    [Theory]
    [InlineData("198.51.100.7")]
    [InlineData("2001:db8::7")]
    public async Task AForwardedHeaderFromOutside_IsIgnored(string peer)
    {
        await using var factory = Host(("AddressLimits:AdminSignIn", "2"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, peer, "203.0.113.20"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, peer, "203.0.113.21"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AdminSignInAsync(client, peer, "203.0.113.22"));
    }

    /// <summary>What a visitor wrote into the header stands before the value of the proxy, and only the last one counts.</summary>
    [Fact]
    public async Task OnlyTheValueTheProxyWrote_Counts()
    {
        await using var factory = Host(("AddressLimits:AdminSignIn", "2"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "192.0.2.1, 203.0.113.30"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "10.0.0.1, 192.0.2.2, 203.0.113.30"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AdminSignInAsync(client, Caddy, "192.0.2.3, 203.0.113.30"));
    }

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("172.31.255.1")]
    [InlineData("192.168.96.4")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:172.18.0.5")] // how Kestrel shows an IPv4 peer on its dual-stack socket
    [InlineData("fd00:abcd::5")]
    public async Task AProxyInAnyPrivateNetwork_IsBelieved(string proxy)
    {
        await using var factory = Host(("AddressLimits:AdminSignIn", "1"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, proxy, "203.0.113.40"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, proxy, "203.0.113.41"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AdminSignInAsync(client, proxy, "203.0.113.40"));
    }

    /// <summary>One visitor has a whole IPv6 /64, so it counts as one address.</summary>
    [Fact]
    public async Task IPv6_IsLimitedByItsNetworkOf64Bits()
    {
        await using var factory = Host(("AddressLimits:AdminSignIn", "2"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "2001:db8:1:2::1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "2001:db8:1:2:ffff:ffff:ffff:ffff"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AdminSignInAsync(client, Caddy, "2001:db8:1:2:1234::9"));

        Assert.Equal(HttpStatusCode.Unauthorized, await AdminSignInAsync(client, Caddy, "2001:db8:1:3::1"));
    }

    /// <summary>Every limited endpoint: its own setting, a bucket of its own, and 429 as a problem with a code.</summary>
    [Theory]
    [InlineData("MiniAppSignIn", "POST", "/api/auth/miniapp", "{\"botId\":0,\"initData\":\"x\"}")]
    [InlineData("AdminSignIn", "POST", "/api/auth/admin", "{\"id\":1}")]
    [InlineData("ImpersonationExchange", "POST", "/api/auth/impersonation/exchange", "{}")]
    [InlineData("Courier", "GET", "/api/courier/page", null)]
    [InlineData("Courier", "POST", "/api/courier/depart", "{}")]
    [InlineData("Courier", "POST", "/api/courier/deliver", "{\"orderIds\":[1]}")]
    [InlineData("Courier", "POST", "/api/courier/cash", "{\"orderId\":1,\"amount\":1,\"clientRequestId\":\"6f0a3c57-0c62-4b0b-9d3a-3f0e6a0c9f11\"}")]
    [InlineData("MapsConfig", "GET", "/api/maps/config", null)]
    [InlineData("ClientErrors", "POST", "/api/client-errors", "{}")]
    [InlineData("CspReports", "POST", "/api/client-errors/csp", "{}")]
    public async Task OverTheLimit_Answers429_AndOnlyThatEndpointIsClosed(string setting, string method, string path, string? json)
    {
        await using var factory = Host(($"AddressLimits:{setting}", "2"));
        using var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var allowed = await SendAsync(client, method, path, json);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.StatusCode);
        }

        using var refused = await SendAsync(client, method, path, json);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(429, body["status"]!.GetValue<int>());
        Assert.Equal("too_many_requests", body["code"]?.GetValue<string>());

        var other = path == "/api/maps/config" ? "/api/courier/page" : "/api/maps/config";
        using var elsewhere = await SendAsync(client, "GET", other, null);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, elsewhere.StatusCode);
    }

    /// <summary>The pay page answers people, not a script: its own 429 page, also for the limit per address.</summary>
    [Fact]
    public async Task PayPage_OverTheLimitOfTheAddress_ShowsItsOwn429Page()
    {
        await using var factory = Host(("AddressLimits:InvoicePay", "2"));
        using var client = factory.CreateClient();
        using var first = await SendAsync(client, "GET", "/pay/x/click", null);
        using var second = await SendAsync(client, "GET", "/pay/y/payme", null);

        using var refused = await SendAsync(client, "GET", "/pay/z/click", null);

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound], [first.StatusCode, second.StatusCode]);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("text/html", refused.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Juda ko&#39;p urinish", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>SPEC: a whole building can share one mobile address at lunch time; admins are few.</summary>
    [Fact]
    public async Task Defaults_AreGenerousForTheMiniApp_AndStrictForAdmins()
    {
        var defaults = new AddressLimitOptions();
        await using var factory = Host(
            ("AddressLimits:MiniAppSignIn", defaults.MiniAppSignIn.ToString(CultureInfo.InvariantCulture)),
            ("AddressLimits:AdminSignIn", defaults.AdminSignIn.ToString(CultureInfo.InvariantCulture)));
        using var client = factory.CreateClient();

        for (var i = 0; i < 600; i++)
        {
            using var response = await SendAsync(client, "POST", "/api/auth/miniapp", "{\"botId\":0,\"initData\":\"x\"}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var admin = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            admin.Add(await AdminSignInAsync(client, Caddy, "203.0.113.50"));
        }

        Assert.All(admin.Take(10), status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, admin[10]);
    }

    private static ApiFactory Host(params (string Key, string Value)[] settings) => new(
        UnreachablePostgres.ConnectionString(), settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value), PeerFilter);

    /// <summary>A payload without a hash: refused (401) before anything is looked up.</summary>
    private static async Task<HttpStatusCode> AdminSignInAsync(HttpClient client, string peer, string forwardedFor)
    {
        using var response = await SendAsync(client, "POST", "/api/auth/admin", "{\"id\":1}", peer, forwardedFor);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string method, string path, string? json, string peer = Caddy, string forwardedFor = "203.0.113.1")
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add(PeerHeader, peer);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request, Ct);
    }

    private static void PeerFilter(IWebHostBuilder builder) =>
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, PeerStartupFilter>());

    /// <summary>The test server has no TCP connection: the peer's address comes from the test's own header, before the app.</summary>
    private sealed class PeerStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, run) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers[PeerHeader].ToString());
                return run(context);
            });
            next(app);
        };
    }
}
