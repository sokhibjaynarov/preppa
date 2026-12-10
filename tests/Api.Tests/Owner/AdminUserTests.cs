using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Tests.Billing;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Api.Tests.Impersonation;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 12: the admin list, role change and removal (owner only). A removal deletes the <c>admin_users</c> row,
/// which every token check reads, so the removed admin's token and impersonation sessions end at once. Admins created here
/// have no Telegram id, so they get none of other tests' owner alerts.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class AdminUserTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    private async Task<(HttpClient Client, SeededAdmin Admin)> AdminAsync(AdminRole role)
    {
        var admin = await SilentAdminAsync(Services, role);
        return (fixture.CreateClient(AdminToken(Services, admin, role)), admin);
    }

    private static async Task<long> AdminIdAsync(IServiceProvider services, SeededAdmin admin) =>
        await WithDbAsync(services, async db => await db.AdminUsers.Where(row => row.UserId == admin.UserId).Select(row => row.Id).SingleAsync(Ct));

    private static async Task<JsonObject> ListedAsync(HttpClient client, long adminId)
    {
        var list = (await client.GetFromJsonAsync<JsonObject>("/api/admin/admins", Ct))!;
        return list["items"]!.AsArray().Select(item => item!.AsObject()).Single(item => item["id"]!.GetValue<long>() == adminId);
    }

    private static Task<HttpResponseMessage> RoleAsync(HttpClient client, long id, string role) =>
        client.PutAsJsonAsync($"/api/admin/admins/{id}", new { role }, Ct);

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, long id) =>
        client.PostAsync($"/api/admin/admins/{id}/remove", null, Ct);

    private static async Task<AuditLogEntry> AuditAsync(IServiceProvider services, string action, long adminId) =>
        await WithDbAsync(services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.Action == action && entry.EntityId == adminId.ToString())
            .OrderByDescending(entry => entry.Id).FirstAsync(Ct));

    [Fact]
    public async Task List_ShowsNameUsernameRoleAndSelf_NeverPhones()
    {
        var (owner, me) = await AdminAsync(AdminRole.Owner);
        var other = await SilentAdminAsync(Services, AdminRole.Support);
        await WithDbAsync(Services, async db => await db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == other.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.FirstName, "Dilnoza").SetProperty(user => user.Username, "dilnoza_admin"), Ct));
        var phone = await WithDbAsync(Services, async db => await db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == other.UserId).Select(user => user.Phone).SingleAsync(Ct));
        using var _ = owner;

        using var response = await owner.GetAsync("/api/admin/admins", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var items = JsonNode.Parse(body)!["items"]!.AsArray().Select(item => item!.AsObject()).ToList();

        Assert.NotNull(phone);
        Assert.DoesNotContain(phone![1..], body, StringComparison.Ordinal);
        Assert.DoesNotContain("phone", body, StringComparison.OrdinalIgnoreCase);
        var self = items.Single(item => item["isSelf"]!.GetValue<bool>());
        Assert.Equal(await AdminIdAsync(Services, me), self["id"]!.GetValue<long>());
        Assert.Equal("owner", self["role"]!.GetValue<string>());
        var listed = await ListedAsync(owner, await AdminIdAsync(Services, other));
        Assert.Equal("Dilnoza", listed["name"]!.GetValue<string>());
        Assert.Equal("dilnoza_admin", listed["username"]!.GetValue<string>());
        Assert.Equal("support", listed["role"]!.GetValue<string>());
        Assert.False(listed["isSelf"]!.GetValue<bool>());
        Assert.NotNull(listed["createdAt"]);
    }

    [Fact]
    public async Task Admins_RoleChange_EndsOldToken()
    {
        var (owner, _) = await AdminAsync(AdminRole.Owner);
        var (support, target) = await AdminAsync(AdminRole.Support);
        using var _1 = owner;
        using var _2 = support;
        var id = await AdminIdAsync(Services, target);
        Assert.Equal(HttpStatusCode.OK, (await support.GetAsync("/api/admin/audit", Ct)).StatusCode);

        using var change = await RoleAsync(owner, id, "owner");

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        using var old = await support.GetAsync("/api/admin/audit", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.Equal("owner", (await ListedAsync(owner, id))["role"]!.GetValue<string>());
        var audit = await AuditAsync(Services, "admin.role_change", id);
        Assert.Equal(AuditActorType.Owner, audit.ActorType);
        Assert.Equal("support", JsonNode.Parse(audit.Before!)!["role"]!.GetValue<string>());
        Assert.Equal("owner", JsonNode.Parse(audit.After!)!["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admins_CannotChangeOwnRole()
    {
        var (owner, me) = await AdminAsync(AdminRole.Owner);
        using var _ = owner;
        var id = await AdminIdAsync(Services, me);

        using var response = await RoleAsync(owner, id, "support");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("owner", (await ListedAsync(owner, id))["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admins_CannotRemoveSelf()
    {
        var (owner, me) = await AdminAsync(AdminRole.Owner);
        using var _ = owner;
        var id = await AdminIdAsync(Services, me);

        using var response = await RemoveAsync(owner, id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("owner", (await ListedAsync(owner, id))["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admins_CannotDemoteLastOwner()
    {
        // Other tests' owners live in the shared database, so the race this guards against (the caller was demoted by
        // another owner a moment ago) is built inside a transaction that is never committed.
        var caller = await SilentAdminAsync(Services, AdminRole.Owner);
        var target = await SilentAdminAsync(Services, AdminRole.Owner);
        var targetId = await AdminIdAsync(Services, target);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        // Other tests add owners all the time; one committed between the demotion below and the check would make the
        // target not the last owner. EXCLUSIVE blocks new admins (not reads) until the rollback.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE admin_users IN EXCLUSIVE MODE", Ct);
        await db.AdminUsers.Where(row => row.Role == AdminRole.Owner && row.Id != targetId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Role, AdminRole.Support), Ct);

        var result = await AdminRoster.ChangeRoleAsync(db, caller.UserId, targetId, AdminRole.Support, Ct);

        Assert.Equal(AdminChange.LastOwner, result);
        Assert.Equal(AdminRole.Owner, await db.AdminUsers.AsNoTracking().Where(row => row.Id == targetId).Select(row => row.Role).SingleAsync(Ct));
        await transaction.RollbackAsync(Ct);
    }

    [Fact]
    public async Task Admins_CannotRemoveLastOwner()
    {
        var caller = await SilentAdminAsync(Services, AdminRole.Owner);
        var target = await SilentAdminAsync(Services, AdminRole.Owner);
        var targetId = await AdminIdAsync(Services, target);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        // Other tests add owners all the time; one committed between the demotion below and the check would make the
        // target not the last owner. EXCLUSIVE blocks new admins (not reads) until the rollback.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE admin_users IN EXCLUSIVE MODE", Ct);
        await db.AdminUsers.Where(row => row.Role == AdminRole.Owner && row.Id != targetId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Role, AdminRole.Support), Ct);

        var result = await AdminRoster.RemoveAsync(db, caller.UserId, targetId, Ct);

        Assert.Equal(AdminChange.LastOwner, result);
        Assert.True(await db.AdminUsers.AnyAsync(row => row.Id == targetId, Ct));
        await transaction.RollbackAsync(Ct);
    }

    [Fact]
    public async Task Admins_DemotingAnotherOwner_WorksWhileAnOwnerRemains()
    {
        var (owner, _) = await AdminAsync(AdminRole.Owner);
        var other = await SilentAdminAsync(Services, AdminRole.Owner);
        using var _1 = owner;
        var id = await AdminIdAsync(Services, other);

        using var response = await RoleAsync(owner, id, "support");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("support", (await ListedAsync(owner, id))["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admins_Remove_EndsTokenAndImpersonationSessions_AndIsAudited()
    {
        var (owner, _) = await AdminAsync(AdminRole.Owner);
        using var _1 = owner;
        var api = ImpersonationApi.For(fixture);
        var target = await api.AdminAsync(AdminRole.Support);
        var cook = await CookAsync(Services, "Admin olib tashlandi");
        var session = await api.SessionAsync(target, cook.CookId);
        var id = await WithDbAsync(Services, async db => await db.AdminUsers.Where(row => row.UserId == target.UserId).Select(row => row.Id).SingleAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync(target.Token, "/api/admin/cooks")).Status);
        Assert.Single(await api.SessionsAsync(cook.CookId));

        using var removed = await RemoveAsync(owner, id);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync(target.Token, "/api/admin/cooks")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync(session.Token, "/api/cook/customers")).Status);
        Assert.Empty(await api.SessionsAsync(cook.CookId));
        Assert.False(await WithDbAsync(Services, async db => await db.AdminUsers.AnyAsync(row => row.Id == id, Ct)));
        var audit = await AuditAsync(Services, "admin.remove", id);
        Assert.Equal("support", JsonNode.Parse(audit.Before!)!["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admins_Remove_KeepsTheirBroadcasts_WithNoAuthor()
    {
        var (owner, _) = await AdminAsync(AdminRole.Owner);
        var author = await SilentAdminAsync(Services, AdminRole.Owner);
        using var _1 = owner;
        var id = await AdminIdAsync(Services, author);
        long broadcastId = 0;
        try
        {
            await WithDbAsync(Services, async db =>
            {
                var broadcast = new Broadcast { Text = "Muallifsiz xabar", Audience = """{"audience":"all"}""", CreatedBy = id, CreatedAt = DateTimeOffset.UtcNow };
                db.Broadcasts.Add(broadcast);
                await db.SaveChangesAsync(Ct);
                broadcastId = broadcast.Id;
            });

            using var removed = await RemoveAsync(owner, id);

            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.Null(await WithDbAsync(Services, async db => await db.Broadcasts.Where(row => row.Id == broadcastId).Select(row => row.CreatedBy).SingleAsync(Ct)));
        }
        finally
        {
            await WithDbAsync(Services, async db => await db.Broadcasts.Where(row => row.Id == broadcastId).ExecuteDeleteAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Admins_UnknownAdminAndBadRole()
    {
        var (owner, _) = await AdminAsync(AdminRole.Owner);
        var other = await SilentAdminAsync(Services, AdminRole.Support);
        using var _1 = owner;
        var id = await AdminIdAsync(Services, other);

        Assert.Equal(HttpStatusCode.NotFound, (await RoleAsync(owner, long.MaxValue, "support")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RemoveAsync(owner, long.MaxValue)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RoleAsync(owner, id, "boss")).StatusCode);
        Assert.Equal("support", (await ListedAsync(owner, id))["role"]!.GetValue<string>());
    }
}
