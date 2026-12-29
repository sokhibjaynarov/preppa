using System.Collections;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Store;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Isolation;

namespace Preppa.Api.Tests.Store;

/// <summary>
/// Criterion 5: the public site gives only the fields listed here, and none of the cook's phone, card, shared or pickup
/// addresses, groups, kitchen point, customers or orders.
/// </summary>
public sealed class StorePrivacyTests(ApiPostgresFixture fixture)
{
    /// <summary>Every field of every answer. A new one is a decision: may anybody on the internet read it?</summary>
    private static readonly string[] Public =
    [
        "name", "photoUrl", "about", "district", "instagramUrl", "accent", "botUsername", "today",
        "delivery", "delivery.mode", "delivery.fixedFee", "delivery.baseFee", "delivery.perKmFee", "delivery.maxRadiusKm",
        "delivery.freeFromSubtotal", "delivery.freeFromPortions", "delivery.freeWithinKm", "delivery.pickup",
        "days", "days.id", "days.date", "days.status", "days.deadlineAt", "days.acceptingOrders", "days.orderUrl",

        "menu.id", "menu.date", "menu.deadlineAt", "menu.deliveryFrom", "menu.deliveryTo", "menu.status", "menu.acceptingOrders", "menu.sellMode",
        "menu.items", "menu.items.id", "menu.items.kind", "menu.items.dishId", "menu.items.setId", "menu.items.name", "menu.items.description",
        "menu.items.category", "menu.items.photoUrl", "menu.items.price", "menu.items.remaining", "menu.items.soldOut", "menu.items.soldOutReason",
        "menu.items.components", "menu.items.components.dishId", "menu.items.components.name", "menu.items.components.category",
        "menu.items.components.qty", "menu.items.components.photoUrl", "menu.items.separateSum", "menu.items.saving", "menu.items.bonuses",

        "dish.id", "dish.name", "dish.description", "dish.category", "dish.photoUrl", "dish.price",
    ];

    [Fact]
    public void Answers_HaveOnlyTheListedFields()
    {
        var fields = Fields(typeof(StoreResponse), "").Concat(Fields(typeof(StoreMenuResponse), "menu.")).Concat(Fields(typeof(StoreDish), "dish."));

        Assert.Equal(Public.Order(StringComparer.Ordinal), fields.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task NothingPrivate_IsInAnyAnswer()
    {
        // The victim's customers, addresses, groups, courier, kitchen point and pickup carry the sentinel; so do the dishes,
        // which are public: they get another name.
        var victim = await CookIsolationTests.SeedVictimAsync(fixture);
        var cookId = victim.World.Cook.CookId;
        await StoreApi.WriteAsync(fixture.Services, async db =>
        {
            await db.Dishes.IgnoreQueryFilters().Where(row => row.CookId == cookId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Name, "Osh"), CustomerApi.Ct);
            await db.Cooks.IgnoreQueryFilters().Where(row => row.Id == cookId).ExecuteUpdateAsync(set => set
                .SetProperty(row => row.Phone, "+998901112233").SetProperty(row => row.Notes, "sentinel-notes"), CustomerApi.Ct);
        });
        var slug = await StoreApi.OpenAsync(fixture.Services, cookId);
        using var visitor = fixture.CreateClient();

        foreach (var path in new[] { "", $"/menus/{victim.World.MenuId}", "/dishes" })
        {
            var (status, body) = await StoreApi.GetAsync(visitor, slug, path);
            Assert.Equal(HttpStatusCode.OK, status);
            foreach (var secret in new[] { "sentinel", "+998", "998901112233", "8600", "MALIKA", "41.29", "69.29", "41.31", "69.27", "Mirzo", CustomerApi.AddressContactName })
            {
                Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
            }
        }

        // The site still says that the order can be picked up; where, only Telegram does.
        var home = JsonNode.Parse((await StoreApi.GetAsync(visitor, slug)).Body)!;
        Assert.True(home["delivery"]!["pickup"]!.GetValue<bool>());
    }

    private static IEnumerable<string> Fields(Type type, string prefix)
    {
        foreach (var property in type.GetProperties())
        {
            var name = prefix + JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            yield return name;

            var inner = property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType)
                ? property.PropertyType.GetGenericArguments()[0]
                : property.PropertyType;
            if (inner.Namespace == typeof(StoreResponse).Namespace)
            {
                foreach (var field in Fields(inner, name + "."))
                {
                    yield return field;
                }
            }
        }
    }
}
