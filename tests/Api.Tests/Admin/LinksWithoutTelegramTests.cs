using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Users;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Admin.HandoverSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Admin;

/// <summary>
/// An invite and a handover are links to the platform bot, whose username the API asks Telegram for once after its start.
/// With Telegram down since then the owner is told so within seconds, and no link that nobody has seen stays open.
/// </summary>
public sealed class LinksWithoutTelegramTests(ApiPostgresFixture fixture)
{
    [Theory]
    [InlineData("refuses")]
    [InlineData("silent")]
    public async Task Create_BotNameUnknown_TelegramDown_IsToldSoon_AndKeepsNoLink(string telegram)
    {
        var cook = await OwnerlessCookAsync(fixture);
        await using var factory = new ApiFactory(fixture.ConnectionString);
        var bot = TelegramUpdates.PlatformBotId(factory.Services);
        var owner = await SilentAdminAsync(factory.Services, AdminRole.Owner);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AdminToken(factory.Services, owner, AdminRole.Owner));
        foreach (var url in new[] { "/api/admin/invites", $"/api/admin/cooks/{cook.Id}/handover" })
        {
            if (telegram == "silent")
            {
                factory.Telegram.Hold(bot, "getMe", _ => true);
            }
            else
            {
                factory.Telegram.Enqueue(bot, "getMe", FakeTelegramResponse.Error(502, "Bad Gateway"));
            }

            var watch = Stopwatch.StartNew();
            using var response = await client.PostAsJsonAsync(url, new { type = "cook" }, Ct);

            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(15));
        }

        Assert.Equal(0, await WithDbAsync(factory.Services, db => db.Invites.CountAsync(invite => invite.CreatedBy == owner.UserId, Ct)));

        // Telegram is back: the same button works.
        using var again = await client.PostAsJsonAsync("/api/admin/invites", new { type = "cook" }, Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var link = JsonNode.Parse(await again.Content.ReadAsStringAsync(Ct))!["link"]!.GetValue<string>();
        Assert.StartsWith($"https://t.me/{factory.Telegram.UsernameOf(bot)}?start=c_", link, StringComparison.Ordinal);
    }
}
