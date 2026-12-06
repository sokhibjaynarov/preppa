using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Oshpazim.Api.Tests.Courier;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>Step 14, Task 9: the audit log list for the cook card's "Audit" tab and the "Audit log" page.</summary>
public sealed class AuditEndpointTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private static async Task AddAsync(IServiceProvider services, AuditLogEntry entry) =>
        await WithDbAsync(services, async db =>
        {
            db.AuditLog.Add(entry);
            await db.SaveChangesAsync(Ct);
        });

    private static AuditLogEntry Entry(long? cookId, string action, long? actorUserId = null, AuditActorType type = AuditActorType.Owner, DateTimeOffset? at = null) => new()
    {
        ActorType = type,
        ActorUserId = actorUserId,
        CookId = cookId,
        Action = action,
        Entity = "cook",
        EntityId = cookId?.ToString(CultureInfo.InvariantCulture),
        CreatedAt = at ?? DateTimeOffset.UtcNow,
    };

    private static async Task<JsonObject> GetAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<JsonObject>(url, Ct))!;

    [Theory]
    [InlineData("to=9999-12-31")]
    [InlineData("from=0001-01-01")]
    [InlineData("from=9999-12-31&to=9999-12-31")]
    public async Task Audit_ExtremeDate_400(string query)
    {
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        using var client = fixture.CreateClient(AdminToken(Services, owner, AdminRole.Owner));

        using var response = await client.GetAsync($"/api/admin/audit?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Audit_HugePage_EmptyNot500()
    {
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        using var client = fixture.CreateClient(AdminToken(Services, owner, AdminRole.Owner));

        using var response = await client.GetAsync($"/api/admin/audit?page={int.MaxValue}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Audit_FiltersByCookAndAction()
    {
        var cook = await CookAsync(Services, "Auditli oshpaz");
        var other = await CookAsync(Services, "Boshqa auditli");
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        await AddAsync(Services, Entry(cook.CookId, "cook.update", owner.UserId));
        await AddAsync(Services, Entry(cook.CookId, "cook.block", owner.UserId));
        await AddAsync(Services, Entry(other.CookId, "cook.update", owner.UserId));
        var old = new DateTimeOffset(Today.AddDays(-30).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(5)).ToUniversalTime();
        await AddAsync(Services, Entry(cook.CookId, "cook.update", owner.UserId, at: old));

        using var client = fixture.CreateClient(AdminToken(Services, owner, AdminRole.Owner));

        var byCook = await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}");
        Assert.Equal(3, byCook["total"]!.GetValue<int>());
        var first = byCook["items"]![0]!;
        Assert.Equal("Auditli oshpaz", first["cookName"]!.GetValue<string>());
        Assert.Equal("Admin", first["actorName"]!.GetValue<string>());
        Assert.Equal("owner", first["actorType"]!.GetValue<string>());

        var byAction = await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}&action=cook.block");
        Assert.Equal(1, byAction["total"]!.GetValue<int>());

        var byActor = await GetAsync(client, $"/api/admin/audit?cookId={other.CookId}&actorUserId={owner.UserId}&actorType=owner");
        Assert.Equal(1, byActor["total"]!.GetValue<int>());
        var noSupport = await GetAsync(client, $"/api/admin/audit?cookId={other.CookId}&actorType=support");
        Assert.Equal(0, noSupport["total"]!.GetValue<int>());

        var day = Today.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var byDate = await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}&from={day}&to={day}");
        Assert.Equal(1, byDate["total"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/audit?actorType=wizard", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/audit?page=0", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/audit?from=nope", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/audit?from=2026-02-02&to=2026-01-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/audit?page=2147483647", Ct)).StatusCode);
    }

    [Fact]
    public async Task Audit_SupportDoesNotSeeBilling()
    {
        var cook = await CookAsync(Services, "Billingli oshpaz");
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        foreach (var action in new[] { "invoice.mark_paid", "plan.update", "billing.settings", "cook.update" })
        {
            await AddAsync(Services, Entry(cook.CookId, action, admin.UserId));
        }

        var phone = ApiSeed.NextPhone();
        await AddAsync(Services, new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = admin.UserId,
            CookId = cook.CookId,
            Action = "cooks.csv_export",
            After = new JsonObject { ["q"] = phone, ["note"] = "abc" }.ToJsonString(),
            CreatedAt = DateTimeOffset.UtcNow,
        });

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var asSupport = await GetAsync(support, $"/api/admin/audit?cookId={cook.CookId}");
        Assert.Equal(2, asSupport["total"]!.GetValue<int>());
        var actions = asSupport["items"]!.AsArray().Select(item => item!["action"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(actions, action => action.StartsWith("invoice.", StringComparison.Ordinal)
            || action.StartsWith("plan.", StringComparison.Ordinal) || action.StartsWith("billing.", StringComparison.Ordinal));
        var csv = asSupport["items"]!.AsArray().Single(item => item!["action"]!.GetValue<string>() == "cooks.csv_export")!;
        Assert.DoesNotContain(phone, csv["after"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("***", csv["after"]!.ToJsonString(), StringComparison.Ordinal);

        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        var asOwner = await GetAsync(owner, $"/api/admin/audit?cookId={cook.CookId}");
        Assert.Equal(5, asOwner["total"]!.GetValue<int>());
        var raw = asOwner["items"]!.AsArray().Single(item => item!["action"]!.GetValue<string>() == "cooks.csv_export")!;
        Assert.Equal(phone, raw["after"]!["q"]!.GetValue<string>());
    }

    [Fact]
    public async Task Audit_SupportDoesNotSeeStatusAutoReason()
    {
        var cook = await CookAsync(Services, "Status auto oshpaz");
        var entry = Entry(cook.CookId, "cook.status_auto", type: AuditActorType.System);
        entry.After = new JsonObject { ["status"] = "active", ["reason"] = "invoice_paid" }.ToJsonString();
        await AddAsync(Services, entry);

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var asSupport = (await GetAsync(support, $"/api/admin/audit?cookId={cook.CookId}&action=cook.status_auto"))["items"]![0]!;
        Assert.Equal("active", asSupport["after"]!["status"]!.GetValue<string>());
        Assert.Null(asSupport["after"]!["reason"]);

        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        var asOwner = (await GetAsync(owner, $"/api/admin/audit?cookId={cook.CookId}&action=cook.status_auto"))["items"]![0]!;
        Assert.Equal("invoice_paid", asOwner["after"]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Audit_ShowsImpersonationReason()
    {
        var cook = await CookAsync(Services, "Kirilgan oshpaz");
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        var entry = Entry(cook.CookId, "impersonation.write", owner.UserId);
        entry.ImpersonatingCookId = cook.CookId;
        entry.Reason = "Mijoz yordam so'radi";
        entry.After = new JsonObject { ["session_id"] = 5 }.ToJsonString();
        await AddAsync(Services, entry);
        await AddAsync(Services, Entry(cook.CookId, "cook.update", owner.UserId));

        using var client = fixture.CreateClient(AdminToken(Services, owner, AdminRole.Owner));
        var items = (await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}&action=impersonation.write"))["items"]!.AsArray();
        var item = Assert.Single(items)!;
        Assert.True(item["impersonating"]!.GetValue<bool>());
        Assert.Equal("Mijoz yordam so'radi", item["reason"]!.GetValue<string>());
        Assert.Equal(5, item["after"]!["session_id"]!.GetValue<int>());

        var plain = (await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}&action=cook.update"))["items"]![0]!;
        Assert.False(plain["impersonating"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Audit_CourierActorName()
    {
        var cook = await CookAsync(Services, "Kuryerli oshpaz");
        var menuId = await MenuAsync(Services, cook.CookId, Today, MenuStatus.Closed);
        long linkId = 0;
        await WithDbAsync(Services, async db =>
        {
            var link = new CourierLink
            {
                CookId = cook.CookId,
                MenuId = menuId,
                CourierName = "Anvar kuryer",
                Token = Guid.NewGuid().ToString("N"),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            };
            db.CourierLinks.Add(link);
            await db.SaveChangesAsync(Ct);
            linkId = link.Id;
        });
        var entry = Entry(cook.CookId, "payment_marked", type: AuditActorType.Courier);
        entry.CourierLinkId = linkId;
        await AddAsync(Services, entry);

        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var item = (await GetAsync(client, $"/api/admin/audit?cookId={cook.CookId}"))["items"]![0]!;
        Assert.Equal("courier", item["actorType"]!.GetValue<string>());
        Assert.Equal("Anvar kuryer", item["courierName"]!.GetValue<string>());
        Assert.Null(item["actorName"]);
    }

    /// <summary>
    /// The rows step 13 really writes: the courier's own actions (depart, cash) name the courier from
    /// <c>courier_links.courier_name</c>; the link's creation is the cook's. Support reads them too, with the departure's
    /// <c>order_ids</c> array intact (phone masking once threw on any array: 500).
    /// </summary>
    [Fact]
    public async Task Audit_RealCourierActions_NameTheCourier()
    {
        var world = await CourierWorld.CreateAsync(fixture);
        var (_, token) = await world.LinkAsync(Services, world.ItParkId);
        using (var courier = CourierWorld.Client(fixture, token))
        {
            using var departed = await courier.PostAsJsonAsync("/api/courier/depart", new { }, Ct);
            Assert.Equal(HttpStatusCode.OK, departed.StatusCode);
            using var cash = await courier.PostAsJsonAsync("/api/courier/cash", new { orderId = world.DilnozaOrder, amount = 10_000, clientRequestId = Guid.NewGuid() }, Ct);
            Assert.Equal(HttpStatusCode.OK, cash.StatusCode);
        }

        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        foreach (var action in new[] { "courier_departed", "courier_cash_entered" })
        {
            var item = Assert.Single((await GetAsync(client, $"/api/admin/audit?cookId={world.CookId}&action={action}"))["items"]!.AsArray())!;
            Assert.Equal(("courier", "Jasur"), (item["actorType"]!.GetValue<string>(), item["courierName"]!.GetValue<string>()));
            Assert.Null(item["actorName"]);
        }

        var departure = (await GetAsync(client, $"/api/admin/audit?cookId={world.CookId}&action=courier_departed"))["items"]![0]!;
        Assert.Equal(
            new[] { world.DilnozaOrder, world.SardorOrder }.Order(),
            departure["after"]!["order_ids"]!.AsArray().Select(id => id!.GetValue<long>()).Order());

        var created =Assert.Single((await GetAsync(client, $"/api/admin/audit?cookId={world.CookId}&action=courier_link_created"))["items"]!.AsArray())!;
        Assert.Equal("cook", created["actorType"]!.GetValue<string>());
        Assert.Null(created["courierName"]);
    }

    [Fact]
    public async Task Audit_RequiresAdmin()
    {
        using var anonymous = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/audit", Ct)).StatusCode);
    }
}
