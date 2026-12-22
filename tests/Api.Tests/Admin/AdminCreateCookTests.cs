using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Admin;
using Preppa.Api.Owner;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Owner;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Owner.OwnerlessSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Admin;

/// <summary>
/// Cook handover PR1 (docs/superpowers/specs/2026-12-10-cook-handover.md §4, §7, §9): the platform owner makes a cook
/// with no owner and no bot ("Oshpaz yaratish"), the admin panel shows it with an "Egasi yo'q" flag, and the
/// platform's numbers, trials and billing leave it out until it is handed over.
/// </summary>
public sealed class AdminCreateCookTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/admin/cooks";

    private IServiceProvider Services => fixture.Services;

    private static MultipartFormDataContent Form(string? name, string? district, byte[]? photo = null, string contentType = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        if (name is not null)
        {
            form.Add(new StringContent(name), "name");
        }

        if (district is not null)
        {
            form.Add(new StringContent(district), "district");
        }

        if (photo is not null)
        {
            var file = new ByteArrayContent(photo);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(file, "file", "photo.jpg");
        }

        return form;
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Response)> CreateAsync(string token, MultipartFormDataContent form)
    {
        using var client = fixture.CreateClient(token);
        var response = await client.PostAsync(Url, form, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), response);
    }

    /// <summary>The name stands in one line of bot messages and becomes the bot's name; PostgreSQL stores no NUL.</summary>
    [Fact]
    public async Task Create_NameAndDistrictAreOneLine()
    {
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        var name = UniqueName("Ixlos food");

        var (status, body, _) = await CreateAsync(AdminToken(Services, owner, AdminRole.Owner), Form($" {name}\r\nosh\0xona ", "Yunus\0obod"));

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(($"{name} osh xona", "Yunus obod"), (body!["name"]!.GetValue<string>(), body["district"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Create_AsOwner_MakesAnOwnerlessBotlessTrialCook_FromAdmin_Audited()
    {
        var owner = await SilentAdminAsync(Services, AdminRole.Owner);
        var name = UniqueName("Ixlos food");

        var (status, body, response) = await CreateAsync(AdminToken(Services, owner, AdminRole.Owner), Form(name, "Yunusobod"));

        Assert.Equal(HttpStatusCode.Created, status);
        var id = body!["id"]!.GetValue<long>();
        Assert.Equal($"/api/admin/cooks/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(name, body["name"]!.GetValue<string>());
        Assert.Equal("Yunusobod", body["district"]!.GetValue<string>());
        Assert.Equal("trial", body["status"]!.GetValue<string>());
        Assert.Equal("admin", body["source"]!.GetValue<string>());
        Assert.False(body["hasOwner"]!.GetValue<bool>());
        Assert.Null(body["trialEndsAt"]);
        Assert.Null(body["telegramUsername"]);
        Assert.Null(body["botUsername"]);
        Assert.Null(body["photoUrl"]);

        Assert.True(await IsOwnerlessAsync(Services, id));
        var defaultWorkDays = await WithDbAsync(Services, db => PlatformSettings.DefaultWorkDaysAsync(db, Ct));
        var cook = await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(row => row.Id == id, Ct));
        Assert.Equal((CookStatus.Trial, null, null, "admin"), (cook.Status, cook.TrialEndsAt, cook.PlanId, cook.Source));
        Assert.Equal(defaultWorkDays, cook.WorkDays);
        Assert.False(await WithDbAsync(Services, db => db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(bot => bot.CookId == id, Ct)));

        var audit = Assert.Single(await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == id && entry.Action == "cook.created_by_admin").ToListAsync(Ct)));
        Assert.Equal((AuditActorType.Owner, (long?)owner.UserId, "cook", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), (audit.ActorType, audit.ActorUserId, audit.Entity, audit.EntityId));
        using var after = JsonDocument.Parse(audit.After!);
        Assert.Equal(name, after.RootElement.GetProperty("display_name").GetString());
    }

    [Fact]
    public async Task Create_AsSupport_Is403_Anonymous401_NothingMade()
    {
        var name = UniqueName("Support oshpaz");

        var (support, _, _) = await CreateAsync(await AdminTokenAsync(Services, AdminRole.Support), Form(name, "Chilonzor"));
        using var anonymous = await fixture.CreateClient().PostAsync(Url, Form(name, "Chilonzor"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, support);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(0, await CountByNameAsync(Services, name));
    }

    public static TheoryData<string?, string?, string> Invalid => new()
    {
        { null, "Yunusobod", "name" },
        { "   ", "Yunusobod", "name" },
        { new string('a', 65), "Yunusobod", "name" },
        { "Ixlos", null, "district" },
        { "Ixlos", "  ", "district" },
        { "Ixlos", new string('d', 65), "district" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Create_InvalidNameOrDistrict_Is400_NamingTheField(string? name, string? district, string field)
    {
        var (status, body, _) = await CreateAsync(await AdminTokenAsync(Services, AdminRole.Owner), Form(name, district));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(body!["errors"]?[field] is not null, body.ToJsonString());
    }

    [Fact]
    public async Task Create_WithPhoto_StoresItUnderTheCooksFolder()
    {
        var (status, body, _) = await CreateAsync(
            await AdminTokenAsync(Services, AdminRole.Owner), Form(UniqueName("Rasmli oshpaz"), "Sergeli", CookApi.Jpeg(400, 400)));

        Assert.Equal(HttpStatusCode.Created, status);
        var id = body!["id"]!.GetValue<long>();
        Assert.NotNull(body["photoUrl"]?.GetValue<string>());
        Assert.Contains(fixture.Factory.Images.Objects.Keys, key => key.StartsWith($"cooks/{id}/photo", StringComparison.Ordinal));
        var photoKey = await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == id).Select(row => row.PhotoKey).SingleAsync(Ct));
        Assert.StartsWith($"cooks/{id}/photo", photoKey);
    }

    [Fact]
    public async Task Create_WithAFileThatIsNotAnImage_Is400_AndMakesNoCook()
    {
        var name = UniqueName("Yomon rasm");

        var (status, _, _) = await CreateAsync(
            await AdminTokenAsync(Services, AdminRole.Owner), Form(name, "Sergeli", "not an image"u8.ToArray()));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(0, await CountByNameAsync(Services, name));
    }

    [Fact]
    public async Task OwnerlessCook_DetailIs200_AndTheListFlagsIt()
    {
        var ownerless = await CookAsync(Services, name: UniqueName("Egasiz"));
        var owned = await CookAsync(Services, name: UniqueName("Egali"));
        await MakeOwnerlessAsync(Services, ownerless.CookId);
        using var client = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        using var detail = await client.GetAsync($"{Url}/{ownerless.CookId}", Ct);
        var list = JsonNode.Parse(await client.GetStringAsync(Url, Ct))!["items"]!.AsArray();

        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var body = JsonNode.Parse(await detail.Content.ReadAsStringAsync(Ct))!;
        Assert.False(body["hasOwner"]!.GetValue<bool>());
        Assert.Null(body["telegramUsername"]);
        Assert.False(list.Single(item => item!["id"]!.GetValue<long>() == ownerless.CookId)!["hasOwner"]!.GetValue<bool>());
        Assert.True(list.Single(item => item!["id"]!.GetValue<long>() == owned.CookId)!["hasOwner"]!.GetValue<bool>());
    }

    [Fact]
    public async Task OwnerlessCook_IsLeftOutOfTheDashboardKpisAndAttention()
    {
        var cook = await CookAsync(Services, status: CookStatus.Trial, trialEndsAt: DateTimeOffset.UtcNow.AddDays(2), registeredDaysAgo: 30);
        await MakeOwnerlessAsync(Services, cook.CookId);
        await RefreshAsync(Services);

        DashboardResponse dashboard;
        await using (var scope = Services.CreateAsyncScope())
        {
            dashboard = await AdminDashboardEndpoints.BuildAsync(
                scope.ServiceProvider.GetRequiredService<PlatformStats>(), scope.ServiceProvider.GetRequiredService<PreppaDbContext>(), [cook.CookId], Ct);
        }

        Assert.Equal((0, 0, 0L), (dashboard.Kpis.Cooks, dashboard.Kpis.Trials, dashboard.Kpis.Mrr));
        Assert.DoesNotContain(dashboard.Attention, item => item.CookId == cook.CookId);
    }

    [Fact]
    public async Task OwnerlessCook_IsLeftOutOfTheOwnerBotsNightlyReportStatsAndTrials()
    {
        var name = UniqueName("Tungi egasiz");
        var cook = await CookAsync(Services, name: name, status: CookStatus.Trial, trialEndsAt: DateTimeOffset.UtcNow.AddDays(3));
        await MakeOwnerlessAsync(Services, cook.CookId);
        await RefreshAsync(Services);
        var bot = Services.GetRequiredService<OwnerBot>();
        var admin = new AdminRecipient(1, Language.Uz, AdminRole.Owner);

        var nightly = await bot.NightlyReportAsync(Language.Uz, DateTimeOffset.UtcNow, [cook.CookId], Ct);
        var stats = await bot.StatsAsync(admin, [cook.CookId], Ct);
        var trials = await bot.TrialsAsync(admin, Ct);

        Assert.DoesNotContain(name, nightly);
        Assert.Contains("Sinovda: 0", stats);
        Assert.DoesNotContain(name, trials);
    }

    [Fact]
    public async Task OwnerlessCook_TrialCannotBeExtended_ItStartsAtTheHandover()
    {
        var owner = await AdminTokenAsync(Services, AdminRole.Owner);
        var (_, body, _) = await CreateAsync(owner, Form(UniqueName("Sinovsiz"), "Olmazor"));
        var id = body!["id"]!.GetValue<long>();
        using var client = fixture.CreateClient(owner);

        using var response = await client.PostAsJsonAsync($"{Url}/{id}/extend-trial", new { days = 7 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == id).Select(row => row.TrialEndsAt).SingleAsync(Ct)));
    }
}
