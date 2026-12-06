using System.Collections;
using System.Globalization;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Tests.Courier;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Admin API names for domain enums (step 14) against every later enum member (step 13 integration). A map that misses a
/// member turns a whole admin list into a 500: <c>Statuses.First(pair =&gt; pair.Value == row.Status)</c> throws, and so
/// does <c>Methods[row.PaymentMethod]</c>.
/// </summary>
public sealed class AdminEnumMappingTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    /// <summary>Every static enum map in <c>Oshpazim.Api.Admin</c>, by "Type.Field".</summary>
    private static Dictionary<string, (Type Enum, IEnumerable Mapped)> EnumMaps()
    {
        var maps = new Dictionary<string, (Type, IEnumerable)>();
        var types = typeof(AdminOrderEndpoints).Assembly.GetTypes().Where(type => type.Namespace == typeof(AdminOrderEndpoints).Namespace);
        foreach (var type in types)
        {
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!field.FieldType.IsGenericType || field.FieldType.GetGenericTypeDefinition() != typeof(Dictionary<,>))
                {
                    continue;
                }

                var (key, value) = (field.FieldType.GetGenericArguments()[0], field.FieldType.GetGenericArguments()[1]);
                if (!key.IsEnum && !value.IsEnum)
                {
                    continue;
                }

                var map = (IDictionary)field.GetValue(null)!;
                maps[$"{type.Name}.{field.Name}"] = key.IsEnum ? (key, map.Keys) : (value, map.Values);
            }
        }

        return maps;
    }

    [Fact]
    public void EveryAdminEnumMap_NamesEveryMemberOnce()
    {
        var maps = EnumMaps();

        // The reflection really finds the maps (a rename would otherwise pass this test with nothing checked).
        Assert.Superset(
            new HashSet<string>
            {
                "AdminOrderEndpoints.Statuses", "AdminOrderEndpoints.PaidStatuses", "AdminOrderEndpoints.Kinds", "AdminOrderEndpoints.Methods",
                "AuditEndpoints.ActorTypes", "BroadcastEndpoints.Audiences", "BroadcastEndpoints.StatusNames",
            },
            maps.Keys.ToHashSet());
        foreach (var (name, (enumType, mapped)) in maps)
        {
            var members = Enum.GetValues(enumType).Cast<object>().Select(Convert.ToInt64).Order().ToList();
            var named = mapped.Cast<object>().Select(Convert.ToInt64).Order().ToList();
            Assert.True(members.SequenceEqual(named), $"{name} names [{string.Join(", ", named)}], {enumType.Name} has [{string.Join(", ", members)}]");
        }
    }

    /// <summary>
    /// The courier's real states reach "Buyurtmalar": "on_the_way" and "delivered" both ways (filter and row), and cash a
    /// courier entered but the cook has not confirmed (a pending payment) leaves the order unpaid.
    /// </summary>
    [Fact]
    public async Task AdminOrders_ShowCourierStates()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        using (var courier = CourierWorld.Client(fixture, token))
        {
            (await courier.PostAsJsonAsync("/api/courier/depart", new { }, Ct)).EnsureSuccessStatusCode();
            (await courier.PostAsJsonAsync("/api/courier/deliver", new { orderIds = new[] { world.DilnozaOrder } }, Ct)).EnsureSuccessStatusCode();
            (await courier.PostAsJsonAsync("/api/courier/cash", new { orderId = world.BoburOrder, amount = 1_000, clientRequestId = Guid.NewGuid() }, Ct))
                .EnsureSuccessStatusCode();
        }

        var date = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.DailyMenus.Where(menu => menu.Id == world.World.MenuId)
            .Select(menu => menu.Date).SingleAsync(Ct));
        var range = $"from={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&to={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        var page = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/orders?{range}&cookId={world.CookId}", Ct))!;
        var rows = page["items"]!.AsArray().ToDictionary(
            item => item!["id"]!.GetValue<long>(),
            item => (item!["status"]!.GetValue<string>(), item["paidStatus"]!.GetValue<string>(), item["addressKind"]!.GetValue<string>()));
        Assert.Equal(("delivered", "unpaid", "shared"), rows[world.DilnozaOrder]);
        Assert.Equal(("on_the_way", "unpaid", "shared"), rows[world.SardorOrder]);
        Assert.Equal(("on_the_way", "unpaid", "personal"), rows[world.BoburOrder]);
        Assert.Equal(("preparing", "unpaid", "shared"), rows[world.KamolaOrder]);

        var onTheWay = (await client.GetFromJsonAsync<JsonObject>($"/api/admin/orders?{range}&cookId={world.CookId}&status=on_the_way", Ct))!;
        Assert.Equal(
            new[] { world.SardorOrder, world.BoburOrder }.Order(),
            onTheWay["items"]!.AsArray().Select(item => item!["id"]!.GetValue<long>()).Order());
    }
}
