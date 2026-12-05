using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Owner;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Impersonation;

/// <summary>An admin as the tests use them: <c>users.id</c>, the admin panel token and the role.</summary>
internal sealed record TestAdmin(long UserId, string Token, AdminRole Role);

/// <summary>A response read to the end: status, body and the problem <c>code</c> when there is one.</summary>
internal sealed record Reply(HttpStatusCode Status, string Body)
{
    public string? Code => Body.Length == 0 ? null : JsonNode.Parse(Body)?["code"]?.GetValue<string>();

    public JsonNode Json => JsonNode.Parse(Body) ?? throw new InvalidOperationException("Empty body.");
}

/// <summary>The exchange answer (<c>POST /api/auth/impersonation/exchange</c>).</summary>
internal sealed record ImpersonationToken(
    string Token, DateTimeOffset ExpiresAt, long UserId, long CookId, string CookName, bool CanWrite, string[] Roles);

/// <summary>
/// "Oshpaz nomidan kirish" through the HTTP API of one host (the shared one, or a test's own host with a clock it moves):
/// an admin starts a session, the Mini App exchanges the one-time code for the cook token.
/// </summary>
internal sealed class ImpersonationApi(IServiceProvider services, Func<HttpClient> createClient)
{
    public const string Reason = "Mijoz shikoyatini tekshirish";

    public static ImpersonationApi For(ApiPostgresFixture fixture) => new(fixture.Services, () => fixture.Factory.CreateClient());

    public static ImpersonationApi For(ApiFactory factory) => new(factory.Services, factory.CreateClient);

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public IServiceProvider Services => services;

    public HttpClient Client(string? token = null)
    {
        var client = createClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        }

        return client;
    }

    /// <summary>An admin with no Telegram id: the platform bot never alerts them (see <see cref="StatsSeed.SilentAdminAsync"/>).</summary>
    public async Task<TestAdmin> AdminAsync(AdminRole role)
    {
        var admin = await StatsSeed.SilentAdminAsync(services, role);
        return new TestAdmin(admin.UserId, StatsSeed.AdminToken(services, admin, role), role);
    }

    public Task<Reply> StartAsync(TestAdmin admin, long cookId, string? reason = Reason, bool write = false) =>
        SendAsync(admin.Token, HttpMethod.Post, $"/api/admin/cooks/{cookId}/impersonation", new { reason, write });

    /// <summary>Starts a session and returns the one-time code from the URL's <c>#imp=</c> fragment.</summary>
    public async Task<string> CodeAsync(TestAdmin admin, long cookId, bool write = false, string reason = Reason)
    {
        var start = await StartAsync(admin, cookId, reason, write);
        Assert.True(start.Status == HttpStatusCode.OK, $"start: {(int)start.Status} {start.Body}");
        return CodeOf(start.Json["url"]!.GetValue<string>());
    }

    public static string CodeOf(string url)
    {
        const string marker = "#imp=";
        var index = url.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0, url);
        return url[(index + marker.Length)..];
    }

    public Task<Reply> ExchangeAsync(string? code) =>
        SendAsync(null, HttpMethod.Post, "/api/auth/impersonation/exchange", new { code });

    public async Task<ImpersonationToken> SessionAsync(TestAdmin admin, long cookId, bool write = false)
    {
        var exchange = await ExchangeAsync(await CodeAsync(admin, cookId, write));
        Assert.True(exchange.Status == HttpStatusCode.OK, $"exchange: {(int)exchange.Status} {exchange.Body}");
        return exchange.Json.Deserialize<ImpersonationToken>(WebJson)!;
    }

    public Task<Reply> EndAsync(string token) => SendAsync(token, HttpMethod.Post, "/api/auth/impersonation/end", new { });

    public Task<Reply> GetAsync(string? token, string path) => SendAsync(token, HttpMethod.Get, path, null);

    public Task<Reply> PostAsync(string? token, string path, object body) => SendAsync(token, HttpMethod.Post, path, body);

    public async Task<Reply> SendAsync(string? token, HttpMethod method, string path, object? body)
    {
        using var client = Client(token);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, Ct);
        return new Reply(response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    public async Task<List<AuditLogEntry>> AuditAsync(long cookId, string action)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().AuditLog
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.CookId == cookId && entry.Action == action)
            .OrderBy(entry => entry.Id)
            .AsNoTracking()
            .ToListAsync(Ct);
    }

    public async Task<List<ImpersonationSession>> SessionsAsync(long cookId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().ImpersonationSessions
            .Where(session => session.CookId == cookId)
            .OrderBy(session => session.Id)
            .AsNoTracking()
            .ToListAsync(Ct);
    }

    private static JsonSerializerOptions WebJson { get; } = new(JsonSerializerDefaults.Web);
}
