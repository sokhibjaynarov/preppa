using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

/// <summary>SPEC: "A oshpaz B oshpazning birorta ham ma'lumotini ololmaydi" — at the DbContext level.</summary>
public sealed class TenantIsolationTests(IsolationFixture data) : IClassFixture<IsolationFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(TenantModel.FilteredEntityNames), MemberType = typeof(TenantModel))]
    public async Task CookA_SeesOwnRowsAndNoneOfCookB(string entity)
    {
        var type = TenantModel.ClrType(entity);
        await using var db = data.Postgres.CreateContext(data.A.CookId);

        var rows = await TenantModel.AllRowsAsync(db, type, Ct);

        Assert.NotEmpty(rows);
        if (type == typeof(User))
        {
            long[] visibleToA = [data.A.OwnerUserId, data.A.CustomerUserId, data.SharedUserId];
            Assert.Equal(visibleToA.Order(), rows.Select(row => (long)TenantModel.Read(row, "Id")!).Order());
        }
        else if (type == typeof(Cook))
        {
            Assert.All(rows, row => Assert.Equal(data.A.CookId, TenantModel.Read(row, "Id")));
        }
        else if (type == typeof(MessageTemplate))
        {
            Assert.All(rows, row => Assert.Contains(TenantModel.Read(row, "CookId"), new object?[] { data.A.CookId, null }));
        }
        else
        {
            Assert.All(rows, row => Assert.Equal(data.A.CookId, TenantModel.Read(row, "CookId")));
        }

        // Control: every row of A's graph is visible, so the assertions above are not vacuous.
        if (type.GetProperty("Id") is not null)
        {
            var ids = rows.Select(row => (long)TenantModel.Read(row, "Id")!).ToHashSet();
            Assert.All(data.A.Rows.Where(row => row.Entity == type), row => Assert.Contains(row.Id, ids));
            Assert.All(data.B.Rows.Where(row => row.Entity == type), row => Assert.DoesNotContain(row.Id, ids));
        }
    }

    [Theory]
    [MemberData(nameof(TenantModel.FilteredEntityNames), MemberType = typeof(TenantModel))]
    public async Task NoTenant_SeesNoRows(string entity)
    {
        await using var db = data.Postgres.CreateContext(cookId: null);

        var rows = await TenantModel.AllRowsAsync(db, TenantModel.ClrType(entity), Ct);

        Assert.Empty(rows);
    }

    [Fact]
    public async Task CookA_CannotFindAnyCookBRowById()
    {
        await using var db = data.Postgres.CreateContext(data.A.CookId);

        // Control: A finds its own rows by primary key.
        foreach (var row in data.A.Rows)
        {
            Assert.NotNull(await db.FindAsync(row.Entity, [row.Id], Ct));
        }

        foreach (var row in data.B.Rows)
        {
            Assert.Null(await db.FindAsync(row.Entity, [row.Id], Ct));
        }
    }

    [Fact]
    public async Task CookA_BulkUpdateAndDeleteOnCookBRows_AffectNothing()
    {
        await using (var db = data.Postgres.CreateContext(data.A.CookId))
        {
            var updatedOrders = await db.Orders
                .Where(order => order.Id == data.B.OrderId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(order => order.Comment, "A was here"), Ct);
            var updatedCooks = await db.Cooks
                .Where(cook => cook.Id == data.B.CookId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(cook => cook.DisplayName, "A was here"), Ct);
            var deletedEvents = await db.Events
                .Where(analyticsEvent => analyticsEvent.CookId == data.B.CookId)
                .ExecuteDeleteAsync(Ct);

            Assert.Equal(0, updatedOrders);
            Assert.Equal(0, updatedCooks);
            Assert.Equal(0, deletedEvents);
        }

        await using var check = data.Postgres.CreateContext(cookId: null);
        var order = await check.Orders.IgnoreQueryFilters().SingleAsync(o => o.Id == data.B.OrderId, Ct);
        var cook = await check.Cooks.IgnoreQueryFilters().SingleAsync(c => c.Id == data.B.CookId, Ct);
        Assert.Null(order.Comment);
        Assert.Equal("Malika opa", cook.DisplayName);
        Assert.True(await check.Events.IgnoreQueryFilters().AnyAsync(e => e.CookId == data.B.CookId, Ct));
    }

    [Fact]
    public async Task SharedCustomer_CookASeesOnlyItsOwnProfile()
    {
        await using var db = data.Postgres.CreateContext(data.A.CookId);

        var user = await db.Users
            .Include(u => u.CustomerProfiles)
            .SingleAsync(u => u.Id == data.SharedUserId, Ct);

        var profile = Assert.Single(user.CustomerProfiles);
        Assert.Equal(data.A.CookId, profile.CookId);
    }
}
