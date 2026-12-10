using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Courier;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Owner.OwnerlessSeed;

namespace Oshpazim.Api.Tests.Impersonation;

/// <summary>
/// Cook handover PR1 (spec §5, §7, §9): the platform owner sets up an admin-made cook (no owner, no bot) through
/// "Oshpaz nomidan kirish": a write session works without a bot, the panel's settings fall back to Uzbek, dishes can
/// be made; support stays read-only. A courier page of a cook that lost its owner still opens.
/// </summary>
public sealed class OwnerlessCookImpersonationTests(ApiPostgresFixture fixture)
{
    private static readonly object Dish = new { name = "Lag'mon", category = "second_course", price = 28_000 };

    private ImpersonationApi Api => ImpersonationApi.For(fixture);

    private static CancellationToken Ct => ImpersonationApi.Ct;

    private async Task<long> CreateOwnerlessAsync(TestAdmin owner)
    {
        using var client = Api.Client(owner.Token);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(UniqueName("Ixlos food")), "name" },
            { new StringContent("Yunusobod"), "district" },
        };
        using var response = await client.PostAsync("/api/admin/cooks", form, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["id"]!.GetValue<long>();
    }

    [Fact]
    public async Task WriteSession_OnABotlessCook_IsIssued_WithoutABotClaim()
    {
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var cookId = await CreateOwnerlessAsync(owner);

        var session = await Api.SessionAsync(owner, cookId, write: true);

        Assert.True(session.CanWrite);
        Assert.Equal(cookId, session.CookId);
        Assert.False(new JsonWebToken(session.Token).TryGetClaim(AuthClaims.BotId, out _));
    }

    [Fact]
    public async Task WriteSession_Settings_ReadUzbek_AndSaveWithoutTouchingAnyUser()
    {
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var cookId = await CreateOwnerlessAsync(owner);
        var session = await Api.SessionAsync(owner, cookId, write: true);

        var read = await Api.GetAsync(session.Token, "/api/cook/settings");
        var saved = await Api.SendAsync(session.Token, HttpMethod.Put, "/api/cook/settings", new
        {
            workDays = new[] { 1, 2, 3, 4, 5, 6 },
            defaultDeadline = "10:30",
            language = "ru",
        });

        Assert.Equal(HttpStatusCode.OK, read.Status);
        Assert.Equal("uz", read.Json["language"]!.GetValue<string>());

        // Cook handover PR2 (§13a.5): the Mini App hides the language field until someone owns the cook.
        Assert.False(read.Json["hasOwner"]!.GetValue<bool>());
        Assert.Null(read.Json["bot"]);
        Assert.Equal(HttpStatusCode.OK, saved.Status);
        Assert.Equal("uz", saved.Json["language"]!.GetValue<string>());
        Assert.Equal("10:30:00", saved.Json["defaultDeadline"]!.GetValue<string>());
        Assert.Equal(6, saved.Json["workDays"]!.AsArray().Count);
    }

    [Fact]
    public async Task WriteSession_MakesDishes_AndOpensTheDailyScreens()
    {
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var cookId = await CreateOwnerlessAsync(owner);
        var session = await Api.SessionAsync(owner, cookId, write: true);

        Assert.Equal(HttpStatusCode.Created, (await Api.PostAsync(session.Token, "/api/cook/dishes", Dish)).Status);
        foreach (var path in new[] { "/api/cook/today", "/api/cook/start", "/api/cook/dishes", "/api/cook/customers", "/api/cook/menus" })
        {
            Assert.Equal(HttpStatusCode.OK, (await Api.GetAsync(session.Token, path)).Status);
        }
    }

    [Fact]
    public async Task SupportSession_OnAnOwnerlessCook_ReadsButCannotWrite()
    {
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var support = await Api.AdminAsync(AdminRole.Support);
        var cookId = await CreateOwnerlessAsync(owner);

        var session = await Api.SessionAsync(support, cookId);

        Assert.False(session.CanWrite);
        Assert.Equal(HttpStatusCode.OK, (await Api.GetAsync(session.Token, "/api/cook/settings")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Api.PostAsync(session.Token, "/api/cook/dishes", Dish)).Status);
    }

    [Fact]
    public async Task CourierPage_OfACookWithNoOwner_StillOpens()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(fixture.Services, world.ItParkId);
        await MakeOwnerlessAsync(fixture.Services, world.CookId);
        using var client = CourierWorld.Client(fixture, token);

        using var page = await client.GetAsync("/api/courier/page", Ct);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }
}
