using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Store;
using Preppa.Api.Tests.Customers;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Store;

/// <summary>A cook's public site in tests: its row, and requests to its host.</summary>
internal static class StoreApi
{
    public const string HostSuffix = ".preppa.test";

    public static string SlugOf(long cookId) => $"cook-{cookId}";

    /// <summary>The cook's site, open unless said otherwise.</summary>
    public static async Task<string> OpenAsync(IServiceProvider services, long cookId, Action<CookSite>? change = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var site = new CookSite { CookId = cookId, Slug = SlugOf(cookId), Enabled = true, UpdatedAt = DateTimeOffset.UtcNow };
        change?.Invoke(site);
        db.CookSites.Add(site);
        await db.SaveChangesAsync(CustomerApi.Ct);
        return site.Slug;
    }

    public static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient client, string slug, string path = "")
    {
        using var response = await client.GetAsync($"https://{slug}{HostSuffix}/api/store{path}", CustomerApi.Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(CustomerApi.Ct));
    }

    public static async Task<T> ReadAsync<T>(IServiceProvider services, HttpClient client, string slug, string path = "") =>
        (await client.GetFromJsonAsync<T>($"https://{slug}{HostSuffix}/api/store{path}", CustomerApi.Json(services), CustomerApi.Ct))!;

    public static async Task WriteAsync(IServiceProvider services, Func<PreppaDbContext, Task> write)
    {
        await using var scope = services.CreateAsyncScope();
        await write(scope.ServiceProvider.GetRequiredService<PreppaDbContext>());
    }

    /// <summary>The ids of the menu's rows on the site.</summary>
    public static async Task<List<long>> RowsAsync(IServiceProvider services, HttpClient client, string slug, long menuId) =>
        [.. (await ReadAsync<StoreMenuResponse>(services, client, slug, $"/menus/{menuId}")).Items.Select(item => item.Id)];
}
