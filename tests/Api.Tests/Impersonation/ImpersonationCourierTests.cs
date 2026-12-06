using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Courier;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Impersonation;

/// <summary>
/// Step 13 inside "Oshpaz nomidan kirish" (step 14 plan decision 3 and 4): an admin acting as the cook never gets a
/// courier credential (making or revoking a link is refused in every mode, and the list shows no link URL, which would
/// open personal addresses and phones), sees a personal stop only as its customer, and the owner's confirm, reject and
/// cancel of the courier's cash are audited as the owner with the session's reason.
/// </summary>
public sealed class ImpersonationCourierTests(ApiPostgresFixture fixture)
{
    private const string Create = "POST /api/cook/menus/{id:long}/courier-links";
    private const string Revoke = "POST /api/cook/courier-links/{id:long}/revoke";

    private ImpersonationApi Api => ImpersonationApi.For(fixture);

    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CourierLink_CreateAndRevoke_AreForbidden_EvenWhenWriting()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (linkId, _) = await world.LinkAsync(Services, world.ItParkId);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var support = await Api.AdminAsync(AdminRole.Support);
        var sessions = new[] { await Api.SessionAsync(owner, world.CookId, write: true), await Api.SessionAsync(support, world.CookId) };
        var before = await LinksAsync(world);

        Assert.Contains(Create, TenantEndpointExtensions.ImpersonationForbidden);
        Assert.Contains(Revoke, TenantEndpointExtensions.ImpersonationForbidden);
        foreach (var session in sessions)
        {
            // Requests the cook's own token would carry out: a free stop of the closed menu, the live link.
            var create = await Api.PostAsync(session.Token, $"/api/cook/menus/{world.World.MenuId}/courier-links",
                new { courierName = "Hijacked", addressIds = new[] { world.BoburHomeId } });
            var revoke = await Api.PostAsync(session.Token, $"/api/cook/courier-links/{linkId}/revoke", new { });
            foreach (var reply in new[] { create, revoke })
            {
                Assert.True((reply.Status, reply.Code) == (HttpStatusCode.Forbidden, "impersonation_not_allowed"),
                    $"write={session.CanWrite}: {(int)reply.Status} {reply.Body}");
            }
        }

        Assert.Equal(before, await LinksAsync(world));
        Assert.Empty(await Api.AuditAsync(world.CookId, "impersonation.write"));

        // The same requests with the cook's own token do change the links, so the check above is not empty.
        using var cook = CookClient(fixture, world.World.Cook);
        using var created = await cook.PostAsJsonAsync($"/api/cook/menus/{world.World.MenuId}/courier-links",
            new { courierName = "Jasur", addressIds = new[] { world.BoburHomeId } }, Ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.NotEqual(before, await LinksAsync(world));
    }

    [Fact]
    public async Task CourierLinks_ShowNoUrl_AndNoPersonalStop_WhileImpersonating()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var support = await Api.AdminAsync(AdminRole.Support);
        var path = $"/api/cook/menus/{world.World.MenuId}/courier-links";

        foreach (var session in new[] { await Api.SessionAsync(owner, world.CookId, write: true), await Api.SessionAsync(support, world.CookId) })
        {
            var reply = await Api.GetAsync(session.Token, path);
            Assert.True(reply.Status == HttpStatusCode.OK, $"{(int)reply.Status} {reply.Body}");
            var link = Assert.Single(reply.Json["links"]!.AsArray())!;
            Assert.Equal("active", link["state"]!.GetValue<string>());
            Assert.Null(link["url"]);
            Assert.DoesNotContain("/c/", reply.Body, StringComparison.Ordinal);

            // The personal stop is its customer only; the shared one keeps its name.
            var home = Assert.Single(reply.Json["addresses"]!.AsArray(), address => address!["id"]!.GetValue<long>() == world.BoburHomeId)!;
            Assert.Equal(("Bobur", true), (home["title"]!.GetValue<string>(), home["hidden"]!.GetValue<bool>()));
            Assert.DoesNotContain("(Uy)", reply.Body, StringComparison.Ordinal);
            var itPark = Assert.Single(reply.Json["addresses"]!.AsArray(), address => address!["id"]!.GetValue<long>() == world.ItParkId)!;
            Assert.False(itPark["hidden"]!.GetValue<bool>());
        }

        // The cook's own panel: the link to send and the stop as "Bobur (Uy)".
        var own = await Api.GetAsync(CustomerApiToken(world), path);
        var ownLink = Assert.Single(own.Json["links"]!.AsArray())!;
        Assert.StartsWith(ApiFactory.MiniAppUrl + "c/", ownLink["url"]!.GetValue<string>(), StringComparison.Ordinal);
        var ownHome = Assert.Single(own.Json["addresses"]!.AsArray(), address => address!["id"]!.GetValue<long>() == world.BoburHomeId)!;
        Assert.Equal(("Bobur (Uy)", false), (ownHome["title"]!.GetValue<string>(), ownHome["hidden"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task CourierCash_ReadOnlyIsRefused_WriteModeIsAuditedAsTheOwner()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId, world.BoburHomeId, world.BankId);
        using (var courier = CourierWorld.Client(fixture, token))
        {
            foreach (var orderId in new[] { world.DilnozaOrder, world.BoburOrder, world.KamolaOrder })
            {
                using var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId, amount = 1_000, clientRequestId = Guid.NewGuid() }, Ct);
                Assert.Equal(HttpStatusCode.OK, cash.StatusCode);
            }
        }

        var pending = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Payments
            .Where(payment => payment.Status == PaymentStatus.Pending).ToDictionaryAsync(payment => payment.OrderId!.Value, payment => payment.Id, Ct));

        // Read only: the courier's cash is a write like any other.
        var support = await Api.AdminAsync(AdminRole.Support);
        var readOnly = await Api.SessionAsync(support, world.CookId);
        foreach (var path in new[]
        {
            $"/api/cook/courier-payments/{pending[world.DilnozaOrder]}/confirm",
            $"/api/cook/courier-payments/{pending[world.BoburOrder]}/reject",
        })
        {
            var refused = await Api.PostAsync(readOnly.Token, path, new { });
            Assert.True((refused.Status, refused.Code) == (HttpStatusCode.Forbidden, "impersonation_read_only"), $"{path}: {(int)refused.Status} {refused.Body}");
        }

        Assert.Equal(3, await CourierWorld.WithDbAsync(Services, world.CookId, db => db.Payments.CountAsync(payment => payment.Status == PaymentStatus.Pending, Ct)));

        // The owner's write session: confirm one, reject one, cancel the third's order.
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var writing = await Api.SessionAsync(owner, world.CookId, write: true);
        var confirm = await Api.PostAsync(writing.Token, $"/api/cook/courier-payments/{pending[world.DilnozaOrder]}/confirm", new { });
        var reject = await Api.PostAsync(writing.Token, $"/api/cook/courier-payments/{pending[world.BoburOrder]}/reject", new { });
        var cancel = await Api.PostAsync(writing.Token, $"/api/cook/orders/{world.KamolaOrder}/cancel", new { });
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK), (confirm.Status, reject.Status, cancel.Status));

        var sessionId = (await Api.SessionsAsync(world.CookId)).Single(session => session.CanWrite).Id;
        foreach (var action in new[] { "courier_payment_confirmed", "courier_payment_rejected", "courier_payment_dropped" })
        {
            var entry = Assert.Single(await Api.AuditAsync(world.CookId, action));
            Assert.Equal(
                (AuditActorType.Owner, (long?)owner.UserId, (long?)world.CookId, ImpersonationApi.Reason),
                (entry.ActorType, entry.ActorUserId, entry.ImpersonatingCookId, entry.Reason));
        }

        Assert.Equal(
            ["POST /api/cook/courier-payments/{id:long}/confirm", "POST /api/cook/courier-payments/{id:long}/reject", "POST /api/cook/orders/{id:long}/cancel"],
            (await Api.AuditAsync(world.CookId, "impersonation.write")).Select(entry => entry.Entity));
        Assert.All(await Api.AuditAsync(world.CookId, "impersonation.write"),
            entry => Assert.Equal(sessionId, JsonNode.Parse(entry.After!)!["session_id"]!.GetValue<long>()));
    }

    private string CustomerApiToken(CourierWorld world) => CustomerApi.CookToken(Services, world.World.Cook);

    /// <summary>The cook's courier links, as one comparable string.</summary>
    private async Task<string> LinksAsync(CourierWorld world)
    {
        var links = await CourierWorld.WithDbAsync(Services, world.CookId, db => db.CourierLinks.AsNoTracking().OrderBy(link => link.Id).ToListAsync(Ct));
        return string.Join(';', links.Select(link => $"{link.Id}|{link.Token}|{link.RevokedAt}|{string.Join(',', link.AddressIds ?? [])}"));
    }
}
