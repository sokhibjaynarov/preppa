using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Tests.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Bonuses;

/// <summary>A bonus of the catalog as the cook API returns it (test-side copy of the contract).</summary>
internal sealed record BonusDto(long Id, string Name, bool Archived, string? PhotoUrl);

/// <summary>
/// Cook bonus helpers (SPEC "Har bir taomga bonus", 2026-12-16). Bonuses and their menu links are seeded with SQL that
/// carries cook_id (the tests stay independent of the production entity types).
/// </summary>
internal static class BonusTestKit
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<BonusDto> CreateAsync(CookApi api, string name) => api.PostAsync<BonusDto>("/api/cook/bonuses", new { name });

    public static async Task<JsonNode> JsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"GET {path}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    public static async Task<JsonNode> SendJsonAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: CookApi.Json) };
        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    /// <summary>The names of a JSON array of bonuses: strings, or objects with a <c>name</c>.</summary>
    public static List<string> Names(JsonNode? bonuses) =>
        bonuses is JsonArray array
            ? [.. array.Select(node => node is JsonValue ? node!.GetValue<string>() : node!["name"]!.GetValue<string>())]
            : [];

    public static List<long> Ids(JsonNode? bonuses) =>
        bonuses is JsonArray array ? [.. array.Select(node => node!["id"]!.GetValue<long>())] : [];

    /// <summary>The menu row (cook API JSON) of a dish or a set.</summary>
    public static JsonNode Row(JsonNode menu, long? dishId = null, long? setId = null) =>
        menu["items"]!.AsArray().Single(item => dishId is not null
            ? item!["dishId"]?.GetValue<long?>() == dishId
            : item!["setId"]?.GetValue<long?>() == setId)!;

    public static async Task<long> SeedBonusAsync(IServiceProvider services, long cookId, string name, bool archived = false)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return (await db.Database.SqlQuery<long>(
                $"INSERT INTO bonus_items (cook_id, name, archived, created_at) VALUES ({cookId}, {name}, {archived}, now()) RETURNING id AS \"Value\"")
            .ToListAsync(Ct)).Single();
    }

    /// <summary>Links <paramref name="bonusIds"/> to a menu row, in order.</summary>
    public static async Task LinkAsync(IServiceProvider services, long cookId, long menuItemId, params long[] bonusIds)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        for (var position = 0; position < bonusIds.Length; position++)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO menu_item_bonuses (cook_id, menu_item_id, bonus_item_id, position) VALUES ({cookId}, {menuItemId}, {bonusIds[position]}, {(short)position})",
                Ct);
        }
    }

    public static async Task RenameAsync(IServiceProvider services, long cookId, long bonusId, string name)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        await db.Database.ExecuteSqlAsync($"UPDATE bonus_items SET name = {name} WHERE id = {bonusId} AND cook_id = {cookId}", Ct);
    }

    public static async Task<int> CountAsync(IServiceProvider services, FormattableString sql)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return (await db.Database.SqlQuery<int>(sql).ToListAsync(Ct)).Single();
    }

    /// <summary>The order lines' snapshot names, "menuItemId:name" in line then position order.</summary>
    public static async Task<List<string>> SnapshotAsync(IServiceProvider services, long orderId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return await db.Database.SqlQuery<string>(
                $"""
                SELECT oi.menu_item_id || ':' || b.name AS "Value" FROM order_item_bonuses b
                JOIN order_items oi ON oi.id = b.order_item_id AND oi.cook_id = b.cook_id
                WHERE oi.order_id = {orderId} ORDER BY oi.menu_item_id, b.position
                """)
            .ToListAsync(Ct);
    }
}
