using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Customers;
using Preppa.Api.Tests.Owner;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Impersonation;

/// <summary>
/// "Oshpaz nomidan kirish" (SPEC "Rollar, kirish va xavfsizlik"; step 14 plan decisions 1–5): an admin starts a session
/// with a reason, a one-time code (60 s, once) becomes a 30-minute cook token, the session ends at once when the admin
/// ends it, leaves <c>admin_users</c> or loses the owner role, and every start, end and write is in <c>audit_log</c>.
/// </summary>
public sealed class ImpersonationTests(ApiPostgresFixture fixture)
{
    private const string Today = "/api/cook/today";

    private static readonly object Dish = new { name = "Lag'mon", category = "second_course", price = 28_000 };

    private ImpersonationApi Api => ImpersonationApi.For(fixture);

    private IServiceProvider Services => fixture.Services;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_RequiresReason()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);

        foreach (var reason in new[] { null, "", "   ", "ab", "  ab  ", new string('x', 501) })
        {
            var reply = await Api.StartAsync(owner, cook.CookId, reason);
            Assert.True(reply.Status == HttpStatusCode.BadRequest, $"'{reason}': {(int)reply.Status} {reply.Body}");
            Assert.NotNull(reply.Json["errors"]?["reason"]);
        }

        Assert.Empty(await Api.SessionsAsync(cook.CookId));

        // The bounds after trimming: 3 and 500 characters.
        Assert.Equal(HttpStatusCode.OK, (await Api.StartAsync(owner, cook.CookId, "  abc  ")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Api.StartAsync(owner, cook.CookId, new string('x', 500))).Status);
        Assert.Equal(["abc", new string('x', 500)], (await Api.SessionsAsync(cook.CookId)).Select(session => session.Reason));
    }

    [Fact]
    public async Task Start_SupportCannotWrite()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await Api.AdminAsync(AdminRole.Support);

        var write = await Api.StartAsync(support, cook.CookId, write: true);

        Assert.Equal(HttpStatusCode.Forbidden, write.Status);
        Assert.Empty(await Api.SessionsAsync(cook.CookId));
        Assert.Equal(HttpStatusCode.OK, (await Api.StartAsync(support, cook.CookId, write: false)).Status);
    }

    [Fact]
    public async Task Start_NeedsAnAdminToken_AndAnExistingCook()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var path = $"/api/admin/cooks/{cook.CookId}/impersonation";
        var body = new { reason = ImpersonationApi.Reason, write = false };

        var unknown = await Api.StartAsync(owner, long.MaxValue);
        var asCook = await Api.PostAsync(CustomerApi.CookToken(Services, cook), path, body);
        var anonymous = await Api.PostAsync(null, path, body);

        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
        Assert.Equal(HttpStatusCode.Forbidden, asCook.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.Status);
        Assert.Empty(await Api.SessionsAsync(cook.CookId));
    }

    [Fact]
    public async Task Start_WritesAudit()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await Api.AdminAsync(AdminRole.Support);
        var owner = await Api.AdminAsync(AdminRole.Owner);

        var read = await Api.StartAsync(support, cook.CookId, "  Menyu ko'rinmayapti  ");
        var write = await Api.StartAsync(owner, cook.CookId, "Narxni tuzatish", write: true);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (read.Status, write.Status));
        var url = read.Json["url"]!.GetValue<string>();
        var code = ImpersonationApi.CodeOf(url);
        Assert.Equal(ApiFactory.MiniAppUrl + "#imp=" + code, url);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", code); // 32 random bytes, base64url without padding

        var sessions = await Api.SessionsAsync(cook.CookId);
        Assert.Equal(2, sessions.Count);
        Assert.Equal(Sha256Hex(code), sessions[0].CodeHash); // the code itself is stored nowhere
        Assert.Equal((false, true), (sessions[0].CanWrite, sessions[1].CanWrite));
        Assert.Equal(TimeSpan.FromMinutes(30), sessions[0].ExpiresAt - sessions[0].CreatedAt);
        Assert.Equal(TimeSpan.FromSeconds(60), sessions[0].CodeExpiresAt - sessions[0].CreatedAt);
        AssertClose(sessions[0].ExpiresAt, read.Json["expiresAt"]!.GetValue<DateTimeOffset>());

        var audit = await Api.AuditAsync(cook.CookId, "impersonation.start");
        Assert.Equal(2, audit.Count);
        AssertActor(audit[0], AuditActorType.Support, support.UserId, cook.CookId);
        Assert.Equal("Menyu ko'rinmayapti", audit[0].Reason);
        Assert.Equal(("impersonation_session", sessions[0].Id.ToString(CultureInfo.InvariantCulture)), (audit[0].Entity, audit[0].EntityId));
        var after = JsonNode.Parse(audit[0].After!)!;
        Assert.Equal("read", after["mode"]!.GetValue<string>());
        AssertClose(sessions[0].ExpiresAt, after["expiresAt"]!.GetValue<DateTimeOffset>());

        AssertActor(audit[1], AuditActorType.Owner, owner.UserId, cook.CookId);
        Assert.Equal("Narxni tuzatish", audit[1].Reason);
        Assert.Equal("write", JsonNode.Parse(audit[1].After!)!["mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task Start_WithoutMiniAppUrl_Is503_AndCreatesNoSession()
    {
        await using var factory = new ApiFactory(fixture.ConnectionString, new Dictionary<string, string?> { ["Telegram:MiniAppUrl"] = "" });
        var api = ImpersonationApi.For(factory);
        var cook = await ApiSeed.SeedCookAsync(factory.Services);
        var owner = await api.AdminAsync(AdminRole.Owner);

        var reply = await api.StartAsync(owner, cook.CookId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.Equal("Mini App URL is not configured", reply.Json["title"]!.GetValue<string>());
        Assert.Empty(await api.SessionsAsync(cook.CookId));
        Assert.Empty(await api.AuditAsync(cook.CookId, "impersonation.start"));
    }

    [Fact]
    public async Task Exchange_IsSingleUse()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await Api.AdminAsync(AdminRole.Support);
        var code = await Api.CodeAsync(support, cook.CookId);

        var first = await Api.ExchangeAsync(code);
        var second = await Api.ExchangeAsync(code);

        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(support.UserId, first.Json["userId"]!.GetValue<long>());
        Assert.Equal(cook.CookId, first.Json["cookId"]!.GetValue<long>());
        Assert.Equal("Cook " + cook.BotId.ToString(CultureInfo.InvariantCulture), first.Json["cookName"]!.GetValue<string>());
        Assert.False(first.Json["canWrite"]!.GetValue<bool>());
        Assert.Equal(["cook"], first.Json["roles"]!.AsArray().Select(role => role!.GetValue<string>()));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_code"), (second.Status, second.Code));
        Assert.NotNull((await Api.SessionsAsync(cook.CookId)).Single().CodeUsedAt);

        // An admin with no Telegram id gets no tg_id claim rather than a made-up one.
        Assert.False(new JsonWebToken(first.Json["token"]!.GetValue<string>()).TryGetPayloadValue<long>("tg_id", out _));
        var me = await Api.GetAsync(first.Json["token"]!.GetValue<string>(), "/api/me");
        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.Null(me.Json["telegramUserId"]);
        Assert.Equal(cook.CookId, me.Json["cookId"]!.GetValue<long>());

        foreach (var bad in new[] { null, "", "nonsense", code + "x", new string('A', 43) })
        {
            var reply = await Api.ExchangeAsync(bad);
            Assert.True((reply.Status, reply.Code) == (HttpStatusCode.BadRequest, "invalid_code"), $"'{bad}': {(int)reply.Status} {reply.Body}");
        }
    }

    [Fact]
    public async Task Exchange_InParallel_GivesExactlyOneToken()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await Api.AdminAsync(AdminRole.Support);
        var code = await Api.CodeAsync(support, cook.CookId);

        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Api.ExchangeAsync(code)));

        Assert.Single(replies, reply => reply.Status == HttpStatusCode.OK);
        Assert.All(replies.Where(reply => reply.Status != HttpStatusCode.OK),
            reply => Assert.Equal((HttpStatusCode.BadRequest, "invalid_code"), (reply.Status, reply.Code)));
    }

    [Fact]
    public async Task Exchange_ExpiresAfter60s()
    {
        await using var host = ClockHost.Start(fixture);
        var cook = await ApiSeed.SeedCookAsync(host.Services);
        var support = await host.Api.AdminAsync(AdminRole.Support);

        var stale = await host.Api.CodeAsync(support, cook.CookId);
        host.Clock.UtcNow += TimeSpan.FromSeconds(61);
        var late = await host.Api.ExchangeAsync(stale);

        var fresh = await host.Api.CodeAsync(support, cook.CookId);
        host.Clock.UtcNow += TimeSpan.FromSeconds(59);
        var inTime = await host.Api.ExchangeAsync(fresh);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_code"), (late.Status, late.Code));
        Assert.Equal(HttpStatusCode.OK, inTime.Status);
        Assert.Null((await host.Api.SessionsAsync(cook.CookId))[0].CodeUsedAt);
    }

    [Fact]
    public async Task Token_LastsThirtyMinutes()
    {
        await using var host = ClockHost.Start(fixture);
        var cook = await ApiSeed.SeedCookAsync(host.Services);

        // Support never gets owner alerts, so this admin may have a Telegram id: it goes into tg_id.
        var seeded = await ApiSeed.SeedAdminAsync(host.Services, AdminRole.Support);
        var support = new TestAdmin(seeded.UserId, StatsSeed.AdminToken(host.Services, seeded, AdminRole.Support), AdminRole.Support);

        var session = await host.Api.SessionAsync(support, cook.CookId);

        var jwt = new JsonWebToken(session.Token);
        var issuedAt = jwt.GetPayloadValue<long>("iat");
        var expires = jwt.GetPayloadValue<long>("exp");
        Assert.Equal(1800, expires - issuedAt);
        Assert.Equal(host.Clock.UtcNow.AddMinutes(30), session.ExpiresAt);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expires), session.ExpiresAt);
        Assert.Equal(["miniapp"], jwt.Audiences);
        Assert.Equal(seeded.UserId.ToString(CultureInfo.InvariantCulture), jwt.Subject);
        Assert.Equal(seeded.TelegramId, jwt.GetPayloadValue<long>("tg_id"));
        Assert.Equal(["cook"], jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value));
        Assert.Equal(cook.CookId, jwt.GetPayloadValue<long>("cook_id"));
        Assert.Equal(cook.BotId, jwt.GetPayloadValue<long>("bot_id"));
        Assert.Equal((await host.Api.SessionsAsync(cook.CookId)).Single().Id, jwt.GetPayloadValue<long>("imp"));
        Assert.False(jwt.GetPayloadValue<bool>("imp_write"));
        Assert.Equal("support", jwt.GetPayloadValue<string>("imp_role"));
    }

    [Fact]
    public async Task Session_EndsAfterThirtyMinutes()
    {
        await using var host = ClockHost.Start(fixture);
        var cook = await ApiSeed.SeedCookAsync(host.Services);
        var support = await host.Api.AdminAsync(AdminRole.Support);
        var session = await host.Api.SessionAsync(support, cook.CookId);

        var first = await host.Api.GetAsync(session.Token, Today);
        host.Clock.UtcNow += TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1);
        var last = await host.Api.GetAsync(session.Token, Today);
        host.Clock.UtcNow += TimeSpan.FromSeconds(2);
        var ended = await host.Api.GetAsync(session.Token, Today);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.Status, last.Status));
        Assert.Equal((HttpStatusCode.Unauthorized, "impersonation_ended"), (ended.Status, ended.Code));
    }

    [Fact]
    public async Task End_EndsSessionNow()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, cook.CookId, write: true);
        var before = await Api.GetAsync(session.Token, Today);

        var end = await Api.EndAsync(session.Token);
        var after = await Api.GetAsync(session.Token, Today);
        var again = await Api.EndAsync(session.Token);
        var ownToken = await Api.EndAsync(CustomerApi.CookToken(Services, cook));

        Assert.Equal(HttpStatusCode.OK, before.Status);
        Assert.Equal(HttpStatusCode.NoContent, end.Status);
        Assert.Equal((HttpStatusCode.Unauthorized, "impersonation_ended"), (after.Status, after.Code));
        Assert.Equal(HttpStatusCode.Unauthorized, again.Status);
        Assert.Equal(HttpStatusCode.Forbidden, ownToken.Status); // the cook's own session is not an impersonation

        var row = (await Api.SessionsAsync(cook.CookId)).Single();
        Assert.NotNull(row.EndedAt);
        var audit = Assert.Single(await Api.AuditAsync(cook.CookId, "impersonation.end"));
        AssertActor(audit, AuditActorType.Owner, owner.UserId, cook.CookId);
        Assert.Equal(("impersonation_session", row.Id.ToString(CultureInfo.InvariantCulture)), (audit.Entity, audit.EntityId));
    }

    /// <summary>
    /// The admin leaves <c>admin_users</c>. <c>impersonation_sessions.admin_user_id</c> is a restrict foreign key, so the
    /// row cannot simply be deleted under a session; moving it to another user is what the check sees the same way:
    /// no <c>admin_users</c> row for the token's user.
    /// </summary>
    [Fact]
    public async Task RemovedAdmin_EndsSession()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var support = await Api.AdminAsync(AdminRole.Support);
        var session = await Api.SessionAsync(support, cook.CookId);
        var before = await Api.GetAsync(session.Token, Today);
        var someoneElse = await ApiSeed.SeedPhoneCustomerAsync(Services, cook.CookId);

        await WithDbAsync(Services, db => db.AdminUsers.Where(admin => admin.UserId == support.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(admin => admin.UserId, someoneElse.UserId), Ct));
        var after = await Api.GetAsync(session.Token, Today);

        Assert.Equal(HttpStatusCode.OK, before.Status);
        Assert.Equal((HttpStatusCode.Unauthorized, "impersonation_ended"), (after.Status, after.Code));
    }

    /// <summary>Plan decision 5: any role change ends the session at once, a read-only one too.</summary>
    [Theory]
    [InlineData(AdminRole.Owner, true, AdminRole.Support)]
    [InlineData(AdminRole.Owner, false, AdminRole.Support)]
    [InlineData(AdminRole.Support, false, AdminRole.Owner)]
    public async Task RoleChange_EndsSession(AdminRole role, bool write, AdminRole newRole)
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var admin = await Api.AdminAsync(role);
        var session = await Api.SessionAsync(admin, cook.CookId, write);
        var before = await Api.GetAsync(session.Token, Today);

        await WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == admin.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Role, newRole), Ct));
        var after = await Api.GetAsync(session.Token, Today);

        Assert.Equal(HttpStatusCode.OK, before.Status);
        Assert.Equal((HttpStatusCode.Unauthorized, "impersonation_ended"), (after.Status, after.Code));
    }

    /// <summary>The role is fixed when the session starts: a demotion before the exchange must not give a live session.</summary>
    [Theory]
    [InlineData(AdminRole.Owner, AdminRole.Support)]
    [InlineData(AdminRole.Support, AdminRole.Owner)]
    public async Task Exchange_AfterRoleChange_InvalidCode(AdminRole role, AdminRole newRole)
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var admin = await Api.AdminAsync(role);
        var code = await Api.CodeAsync(admin, cook.CookId);

        await WithDbAsync(Services, db => db.AdminUsers.Where(row => row.UserId == admin.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Role, newRole), Ct));
        var reply = await Api.ExchangeAsync(code);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_code"), (reply.Status, reply.Code));
    }

    [Fact]
    public async Task Impersonation_DoesNotTouchLastActiveAt()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, cook.CookId, write: true);

        Assert.Equal(HttpStatusCode.OK, (await Api.GetAsync(session.Token, Today)).Status);
        Assert.Equal(HttpStatusCode.Created, (await Api.PostAsync(session.Token, "/api/cook/dishes", Dish)).Status);
        Assert.Null(await LastActiveAtAsync(cook.CookId));

        // The cook's own request does record it, so the check above is not empty.
        Assert.Equal(HttpStatusCode.OK, (await Api.GetAsync(CustomerApi.CookToken(Services, cook), Today)).Status);
        Assert.NotNull(await LastActiveAtAsync(cook.CookId));
    }

    [Fact]
    public async Task Preview_RefusedDuringImpersonation()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);

        foreach (var write in new[] { false, true })
        {
            var session = await Api.SessionAsync(owner, cook.CookId, write);
            var preview = await Api.PostAsync(session.Token, "/api/auth/miniapp/preview", new { });
            Assert.True((preview.Status, preview.Code) == (HttpStatusCode.Forbidden, "impersonation_not_allowed"), $"write={write}: {(int)preview.Status} {preview.Body}");
        }
    }

    [Fact]
    public async Task WriteMode_IsAudited()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        var (customer, orderId) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        var cookId = world.Cook.CookId;
        var profileId = customer.ProfileId!.Value;
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, cookId, write: true);

        var read = await Api.GetAsync(session.Token, Today);
        var dish = await Api.PostAsync(session.Token, "/api/cook/dishes", Dish);
        var invalid = await Api.PostAsync(session.Token, "/api/cook/dishes", new { name = "", category = "second_course", price = 1 });
        var payment = await Api.PostAsync(session.Token, $"/api/cook/customers/{profileId}/payments",
            new { clientRequestId = Guid.NewGuid(), amount = 10_000, method = "cash" });
        var paid = await Api.PostAsync(session.Token, $"/api/cook/orders/{orderId}/payment", new { method = "cash" });

        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.BadRequest, HttpStatusCode.Created, HttpStatusCode.OK),
            (read.Status, dish.Status, invalid.Status, payment.Status, paid.Status));

        // Each successful write, by route template; reads and refused writes are not.
        var writes = await Api.AuditAsync(cookId, "impersonation.write");
        Assert.Equal(
            ["POST /api/cook/dishes/", "POST /api/cook/customers/{id:long}/payments", "POST /api/cook/orders/{id:long}/payment"],
            writes.Select(entry => entry.Entity));
        var profile = profileId.ToString(CultureInfo.InvariantCulture);
        Assert.Equal([null, profile, orderId.ToString(CultureInfo.InvariantCulture)], writes.Select(entry => entry.EntityId));
        Assert.Equal([201, 201, 200], writes.Select(entry => JsonNode.Parse(entry.After!)!["status"]!.GetValue<int>()));
        Assert.All(writes, entry => AssertActor(entry, AuditActorType.Owner, owner.UserId, cookId));

        // Each change row carries the session's reason and its id.
        var sessionId = (await Api.SessionsAsync(cookId)).Single().Id;
        Assert.All(writes, entry => Assert.Equal(ImpersonationApi.Reason, entry.Reason));
        Assert.All(writes, entry => Assert.Equal(sessionId, JsonNode.Parse(entry.After!)!["session_id"]!.GetValue<long>()));

        // The money audits name the owner acting as the cook, not the cook, with the session's reason.
        foreach (var action in new[] { "payment_recorded", "payment_marked" })
        {
            var entry = Assert.Single(await Api.AuditAsync(cookId, action));
            AssertActor(entry, AuditActorType.Owner, owner.UserId, cookId);
            Assert.Equal(ImpersonationApi.Reason, entry.Reason);
        }
    }

    [Fact]
    public async Task ForbiddenEvenWhenWriting()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var cookId = world.Cook.CookId;
        var (customer, _) = await OrderAsync(fixture, world, "Dilnoza");
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var support = await Api.AdminAsync(AdminRole.Support);
        var sessions = new[] { await Api.SessionAsync(owner, cookId, write: true), await Api.SessionAsync(support, cookId) };
        var mapped = MappedRoutes();
        var linkTokens = await GroupLinkTokensAsync(cookId);

        // A phone customer's personal address: the cook's write routes for it would succeed without the gate.
        var cookToken = CustomerApi.CookToken(Services, world.Cook);
        var phoneCustomer = await Api.PostAsync(cookToken, "/api/cook/customers", new { name = "Aziza", phone = "90 765 43 21" });
        Assert.True(phoneCustomer.Status == HttpStatusCode.Created, $"{(int)phoneCustomer.Status} {phoneCustomer.Body}");
        var phoneCustomerId = phoneCustomer.Json["id"]!.GetValue<long>();
        var home = await Api.PostAsync(cookToken, $"/api/cook/customers/{phoneCustomerId}/addresses", new { name = "Uy", addressText = "Chilonzor 9" });
        Assert.True(home.Status == HttpStatusCode.Created, $"{(int)home.Status} {home.Body}");
        var homeId = home.Json["id"]!.GetValue<long>();
        var personal = await PersonalAddressesAsync(cookId);

        // Plan decision 3 (with step 13's courier link, made or revoked: ImpersonationCourierTests), the g_ group-attach
        // link (review ruling), a personal address the admin cannot see (review ruling on Task 3), step 16's receipt image and
        // the erasure of a phone customer's data, which cannot be undone.
        Assert.Equal(
            [
                "GET /api/cook/group-link/", "GET /api/cook/location-request", "GET /api/cook/orders/{id:long}/receipts/{receiptId:long}/image",
                "POST /api/cook/courier-links/{id:long}/revoke",
                "POST /api/cook/customers/{id:long}/addresses", "POST /api/cook/customers/{id:long}/addresses/{addressId:long}/deactivate",
                "POST /api/cook/customers/{id:long}/forget",
                "POST /api/cook/group-link/rotate", "POST /api/cook/location-request",
                "POST /api/cook/menus/{id:long}/courier-links", "PUT /api/cook/customers/{id:long}/addresses/{addressId:long}",
            ],
            TenantEndpointExtensions.ImpersonationForbidden.Order(StringComparer.Ordinal));
        foreach (var session in sessions)
        {
            foreach (var route in TenantEndpointExtensions.ImpersonationForbidden)
            {
                Assert.Contains(route, mapped); // a renamed route must not drop out of the list unnoticed
                var method = route[..route.IndexOf(' ', StringComparison.Ordinal)];
                var addressRoute = route.Contains("/addresses", StringComparison.Ordinal);
                var phoneCustomerRoute = addressRoute || route.EndsWith("/forget", StringComparison.Ordinal);
                var path = route[(method.Length + 1)..]
                    .Replace("{id:long}", (phoneCustomerRoute ? phoneCustomerId : customer.ProfileId!.Value).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{addressId:long}", homeId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{receiptId:long}", "1", StringComparison.Ordinal); // the gate refuses before any lookup
                object? body = method == "GET" ? null
                    : addressRoute ? new { name = "Hijacked", addressText = "Hijacked" }
                    : new { clientRequestId = Guid.NewGuid() };
                var reply = await Api.SendAsync(session.Token, new HttpMethod(method), path, body);
                Assert.True(
                    (reply.Status, reply.Code) == (HttpStatusCode.Forbidden, "impersonation_not_allowed"),
                    $"{route} (write={session.CanWrite}): {(int)reply.Status} {reply.Body}");
            }
        }

        Assert.Empty(await Api.AuditAsync(cookId, "impersonation.write"));
        Assert.False(await WithDbAsync(Services, db => db.LocationRequests.AnyAsync(
            request => request.UserId == owner.UserId || request.UserId == support.UserId, Ct)));
        Assert.Equal(linkTokens, await GroupLinkTokensAsync(cookId));
        Assert.Equal(personal, await PersonalAddressesAsync(cookId));
        Assert.Equal("Aziza", await WithDbAsync(Services, db => db.CookCustomers.IgnoreQueryFilters()
            .Where(row => row.Id == phoneCustomerId).Select(row => row.User.FirstName).SingleAsync(Ct)));

        // The cook's own request does create the link token, so the check above is not empty.
        Assert.Equal(HttpStatusCode.OK, (await Api.GetAsync(CustomerApi.CookToken(Services, world.Cook), "/api/cook/group-link")).Status);
        Assert.NotEqual(linkTokens, await GroupLinkTokensAsync(cookId));
    }

    private Task<int> GroupLinkTokensAsync(long cookId) =>
        WithDbAsync(Services, db => db.GroupLinkTokens.IgnoreQueryFilters().CountAsync(row => row.CookId == cookId, Ct));

    /// <summary>The cook's personal addresses and every customer's default address, as one comparable string.</summary>
    private async Task<string> PersonalAddressesAsync(long cookId)
    {
        var addresses = await WithDbAsync(Services, db => db.Addresses.IgnoreQueryFilters()
            .Where(row => row.CookId == cookId && row.Kind == AddressKind.Personal).OrderBy(row => row.Id)
            .Select(row => $"{row.Id}|{row.Name}|{row.AddressText}|{row.Active}").ToListAsync(Ct));
        var defaults = await WithDbAsync(Services, db => db.CookCustomers.IgnoreQueryFilters()
            .Where(row => row.CookId == cookId).OrderBy(row => row.Id)
            .Select(row => $"{row.Id}:{row.DefaultAddressId}").ToListAsync(Ct));
        return string.Join(';', addresses) + "#" + string.Join(';', defaults);
    }

    [Fact]
    public async Task CodeAndToken_AreNeverLogged()
    {
        var cook = await ApiSeed.SeedCookAsync(Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var code = await Api.CodeAsync(owner, cook.CookId, write: true);

        var exchange = await Api.ExchangeAsync(code);
        await Api.ExchangeAsync(code);
        var token = exchange.Json["token"]!.GetValue<string>();
        await Api.GetAsync(token, Today);
        await Api.PostAsync(token, "/api/cook/dishes", Dish);
        await Api.EndAsync(token);
        var ended = await Api.GetAsync(token, Today);

        Assert.Equal(HttpStatusCode.Unauthorized, ended.Status);
        var entries = fixture.Logs.Entries;
        Assert.Contains(entries, entry => entry.StartsWith("[Debug]", StringComparison.Ordinal) || entry.StartsWith("[Trace]", StringComparison.Ordinal));
        foreach (var secret in new[] { code, token })
        {
            Assert.DoesNotContain(entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    // ---- helpers ----

    private HashSet<string> MappedRoutes() =>
        [.. Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))];

    private static void AssertActor(AuditLogEntry entry, AuditActorType type, long userId, long cookId) =>
        Assert.Equal((type, (long?)userId, (long?)cookId, (long?)cookId), (entry.ActorType, entry.ActorUserId, entry.CookId, entry.ImpersonatingCookId));

    /// <summary>The database keeps microseconds, JSON and .NET keep 100 ns ticks.</summary>
    private static void AssertClose(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.True((expected - actual).Duration() < TimeSpan.FromMilliseconds(1), $"{expected:O} vs {actual:O}");

    private static string Sha256Hex(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private Task<DateTimeOffset?> LastActiveAtAsync(long cookId) =>
        WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(cook => cook.Id == cookId).Select(cook => cook.LastActiveAt).SingleAsync(Ct));

    /// <summary>A host of its own whose clock the test moves (whole seconds, as in JWT times); shares the database.</summary>
    private sealed class ClockHost : IAsyncDisposable
    {
        private ClockHost(ApiFactory factory, ManualTimeProvider clock)
        {
            Factory = factory;
            Clock = clock;
            Api = ImpersonationApi.For(factory);
        }

        public ApiFactory Factory { get; }

        public ManualTimeProvider Clock { get; }

        public ImpersonationApi Api { get; }

        public IServiceProvider Services => Factory.Services;

        public static ClockHost Start(ApiPostgresFixture fixture)
        {
            var clock = new ManualTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
                services => services.AddSingleton<TimeProvider>(clock)));
            return new ClockHost(factory, clock);
        }

        public ValueTask DisposeAsync() => Factory.DisposeAsync();
    }
}
