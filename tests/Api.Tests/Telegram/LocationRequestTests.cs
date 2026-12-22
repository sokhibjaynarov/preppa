using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Customers;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// The map fallback (SPEC "Joylashuv va xarita", acceptance Q8): when the map cannot load, the Mini App asks the cook's
/// bot to send a <c>request_location</c> button; the location counts only from this user, in this bot's private chat,
/// while the 10-minute request is open. No coordinates in the logs.
/// </summary>
public sealed class LocationRequestTests(ApiPostgresFixture fixture)
{
    private const double Lat = 41.2995;
    private const double Lng = 69.2401;

    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Customer_RequestThenOwnLocation_IsReceived_BotRemovesTheKeyboardAndOffersTheMiniApp()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: true);
        using var client = fixture.CreateClient(customer.Token);

        using var none = await client.GetAsync("/api/customer/location-request", Ct);
        Assert.Equal("none", (await StatusAsync(none))["status"]!.GetValue<string>());

        using var started = await client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var request = Assert.Single(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
        Assert.Contains("request_location", request.Field("reply_markup"));
        Assert.Equal(1, await ExpiringWithTheRequestAsync(customer)); // a button that comes after its 10 minutes does nothing
        Assert.Equal("pending", (await StatusAsync(await client.GetAsync("/api/customer/location-request", Ct)))["status"]!.GetValue<string>());

        using var webhook = fixture.CreateClient();
        using var delivered = await TelegramUpdates.PostAsync(
            webhook, world.Cook.BotId, world.Cook.WebhookSecret, TelegramUpdates.Location(TelegramUpdates.User(customer.TelegramId), Lat, Lng), Ct);
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);

        var received = await StatusAsync(await client.GetAsync("/api/customer/location-request", Ct));
        Assert.Equal(("received", Lat, Lng), (received["status"]!.GetValue<string>(), received["lat"]!.GetValue<double>(), received["lng"]!.GetValue<double>()));
        var replies = (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId)).Skip(1).ToList();
        Assert.Contains(replies, reply => reply.Field("reply_markup")?.Contains("remove_keyboard", StringComparison.Ordinal) == true);
        Assert.Contains(replies, reply => reply.Field("reply_markup")?.Contains("web_app", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(fixture.Logs.Entries, entry => entry.Contains("41.2995", StringComparison.Ordinal) || entry.Contains("69.2401", StringComparison.Ordinal));
    }

    /// <summary>The messages to the customer that are not sent after the moment their location request ends.</summary>
    private async Task<int> ExpiringWithTheRequestAsync(SeededCustomer customer)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        return await db.OutboxMessages.CountAsync(
            message => message.ChatId == customer.TelegramId
                && db.LocationRequests.Any(request => request.UserId == customer.UserId && request.ExpiresAt == message.ExpiresAt), Ct);
    }

    [Fact]
    public async Task WithoutWriteAccess_TheMiniAppAsksForItFirst()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: false);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct);

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "write_access_required");
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, customer.TelegramId));
    }

    [Fact]
    public async Task Ignored_WithoutARequest_Expired_InAGroup_Forwarded_OrFromAnotherUser()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: true);
        var other = await CustomerApi.CustomerAsync(Services, world, canMessage: true, firstName: "Boshqa");
        using var client = fixture.CreateClient(customer.Token);
        using var webhook = fixture.CreateClient();
        var from = TelegramUpdates.User(customer.TelegramId);

        // No request yet.
        await DeliverAsync(webhook, world, TelegramUpdates.Location(from, Lat, Lng));
        Assert.Equal(0, await RequestCountAsync(customer.UserId));

        using var started = await client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);

        // In a group, forwarded, or another user's location: the request stays pending.
        await DeliverAsync(webhook, world, TelegramUpdates.GroupLocation(-world.GroupId - 1_000_000, customer.TelegramId, Lat, Lng));
        await DeliverAsync(webhook, world, TelegramUpdates.Location(from, Lat, Lng, forwarded: true));
        await DeliverAsync(webhook, world, TelegramUpdates.Location(TelegramUpdates.User(other.TelegramId), Lat, Lng));
        Assert.Equal("pending", (await StatusAsync(await client.GetAsync("/api/customer/location-request", Ct)))["status"]!.GetValue<string>());

        // Expired: 10 minutes and 1 second ago.
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Database.ExecuteSqlAsync($"""
                UPDATE location_requests SET expires_at = now() - interval '1 second' WHERE user_id = {customer.UserId}
                """, Ct);
        }

        await DeliverAsync(webhook, world, TelegramUpdates.Location(from, Lat, Lng));
        Assert.Equal("expired", (await StatusAsync(await client.GetAsync("/api/customer/location-request", Ct)))["status"]!.GetValue<string>());
    }

    /// <summary>Plan decision 7: a cook whose phone cannot show the map sends the point through their own bot.</summary>
    [Fact]
    public async Task Cook_SameFallback_ThroughTheirOwnBot()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var started = await api.Client.PostAsJsonAsync("/api/cook/location-request", new { }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Single(await Outbox.MessagesAsync(fixture.Factory, api.Cook.BotId, api.Cook.OwnerTelegramId));

        using var webhook = fixture.CreateClient();
        await TelegramUpdates.PostAsync(
            webhook, api.Cook.BotId, api.Cook.WebhookSecret, TelegramUpdates.Location(TelegramUpdates.User(api.Cook.OwnerTelegramId), Lat, Lng), Ct);

        var received = await StatusAsync(await api.Client.GetAsync("/api/cook/location-request", Ct));
        Assert.Equal(("received", Lat), (received["status"]!.GetValue<string>(), received["lat"]!.GetValue<double>()));
    }

    private async Task DeliverAsync(HttpClient webhook, CustomerWorld world, JsonObject update)
    {
        using var response = await TelegramUpdates.PostAsync(webhook, world.Cook.BotId, world.Cook.WebhookSecret, update, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<JsonObject> StatusAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.IsSuccessStatusCode, body);
            return JsonNode.Parse(body)!.AsObject();
        }
    }

    private async Task<int> RequestCountAsync(long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().LocationRequests.CountAsync(row => row.UserId == userId, Ct);
    }
}
