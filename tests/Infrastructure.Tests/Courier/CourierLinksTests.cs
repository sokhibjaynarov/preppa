using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Courier;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Courier;

/// <summary>Step 13 (SPEC "Kuryer" 1–2, decisions 3, 4, 17): the cook's courier links.</summary>
public sealed class CourierLinksTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ForChosenAddresses_24Hours_TokenOpensTheScope_AuditHasNoToken()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        await using var db = fixture.CreateContext(world.CookId);

        var result = await new CourierLinks(db, world.Clock).CreateAsync(world.MenuId, [world.BankId, world.ItParkId, world.ItParkId], "  Jasur ", world.Seed.OwnerUserId, Ct);

        Assert.Null(result.Error);
        var link = result.Link!;
        Assert.Equal([Math.Min(world.ItParkId, world.BankId), Math.Max(world.ItParkId, world.BankId)], link.AddressIds!);
        Assert.Equal("Jasur", link.CourierName);
        Assert.Equal(world.Clock.Now.AddHours(24), link.ExpiresAt);
        Assert.Equal(CourierLinkRules.TokenLength, link.Token!.Length);

        var scope = await CourierLinks.FindActiveAsync(db, link.Token, world.Clock.Now, Ct);
        Assert.Equal((link.Id, world.CookId, world.MenuId), (scope!.LinkId, scope.CookId, scope.MenuId));
        Assert.True(scope.Covers(world.BankId));
        Assert.False(scope.Covers(world.HomeId));

        var audit = await db.AuditLog.SingleAsync(row => row.Action == "courier_link_created" && row.CookId == world.CookId, Ct);
        Assert.Equal(AuditActorType.Cook, audit.ActorType);
        Assert.DoesNotContain(link.Token, audit.After!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_ExpiredAt24Hours_RevokedAndUnknown_AllNull()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        await using var db = fixture.CreateContext(world.CookId);
        var links = new CourierLinks(db, world.Clock);
        var first = (await links.CreateAsync(world.MenuId, [world.ItParkId], null, world.Seed.OwnerUserId, Ct)).Link!;
        var second = (await links.CreateAsync(world.MenuId, [world.BankId], null, world.Seed.OwnerUserId, Ct)).Link!;
        var token = second.Token!;

        Assert.NotNull(await CourierLinks.FindActiveAsync(db, first.Token, world.Clock.Now.AddHours(24).AddSeconds(-1), Ct));
        Assert.Null(await CourierLinks.FindActiveAsync(db, first.Token, world.Clock.Now.AddHours(24), Ct));

        Assert.Null((await links.RevokeAsync(second.Id, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Null(await CourierLinks.FindActiveAsync(db, token, world.Clock.Now, Ct));
        Assert.Null(await CourierLinks.FindActiveAsync(db, CourierLinkRules.NewToken(), world.Clock.Now, Ct));
        Assert.Null(await CourierLinks.FindActiveAsync(db, null, world.Clock.Now, Ct));
        Assert.Null(await CourierLinks.FindActiveAsync(db, "x", world.Clock.Now, Ct));

        // Revoking keeps the row (payments name it) and a second revoke writes nothing.
        Assert.Null((await links.RevokeAsync(second.Id, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(1, await db.AuditLog.CountAsync(row => row.Action == "courier_link_revoked" && row.CookId == world.CookId, Ct));
        var row = await db.CourierLinks.AsNoTracking().SingleAsync(link => link.Id == second.Id, Ct);
        Assert.Null(row.Token);
        Assert.NotNull(row.RevokedAt);
    }

    [Fact]
    public async Task AddressOnAnotherActiveLink_IsRefused_UntilThatLinkIsRevokedOrExpired()
    {
        var world = await CourierSeed.CreateAsync(fixture, Ct);
        await using var db = fixture.CreateContext(world.CookId);
        var links = new CourierLinks(db, world.Clock);
        var first = (await links.CreateAsync(world.MenuId, [world.ItParkId, world.BankId], null, world.Seed.OwnerUserId, Ct)).Link!;

        Assert.Equal(CourierLinkError.AddressAlreadyAssigned, (await links.CreateAsync(world.MenuId, [world.BankId, world.HomeId], null, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Null((await links.CreateAsync(world.MenuId, [world.HomeId], null, world.Seed.OwnerUserId, Ct)).Error);

        await links.RevokeAsync(first.Id, world.Seed.OwnerUserId, Ct);
        Assert.Null((await links.CreateAsync(world.MenuId, [world.BankId], null, world.Seed.OwnerUserId, Ct)).Error);

        world.Clock.Now = world.Clock.Now.AddHours(25);
        Assert.Null((await links.CreateAsync(world.MenuId, [world.BankId, world.HomeId, world.ItParkId], null, world.Seed.OwnerUserId, Ct)).Error);
    }

    [Fact]
    public async Task Refusals_OpenMenu_NoAddresses_UnknownAddress_LongName_AnotherCooksMenu()
    {
        var open = await CourierSeed.CreateAsync(fixture, Ct, close: false);
        await using (var db = fixture.CreateContext(open.CookId))
        {
            Assert.Equal(CourierLinkError.MenuNotClosed, (await new CourierLinks(db, open.Clock).CreateAsync(open.MenuId, [open.ItParkId], null, open.Seed.OwnerUserId, Ct)).Error);
        }

        var world = await CourierSeed.CreateAsync(fixture, Ct);
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var cookDb = fixture.CreateContext(world.CookId);
        var links = new CourierLinks(cookDb, world.Clock);
        Assert.Equal(CourierLinkError.NoAddresses, (await links.CreateAsync(world.MenuId, [], null, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(CourierLinkError.UnknownAddress, (await links.CreateAsync(world.MenuId, [graph.AddressId], null, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(CourierLinkError.InvalidName, (await links.CreateAsync(world.MenuId, [world.ItParkId], new string('a', 61), world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(CourierLinkError.NotFound, (await links.CreateAsync(graph.MenuId, [graph.AddressId], null, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(CourierLinkError.NotFound, (await links.RevokeAsync(graph.CourierLinkId, world.Seed.OwnerUserId, Ct)).Error);
        Assert.Equal(0, await cookDb.CourierLinks.CountAsync(Ct));
    }
}
