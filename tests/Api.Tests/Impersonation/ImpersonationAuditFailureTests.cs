using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Impersonation;

/// <summary>
/// Step 14 follow-up: the <c>impersonation.write</c> row is written after the handler has committed its change. If
/// that insert fails, the change has still happened: the answer stays the handler's (not a 500 that invites a repeat of
/// a non-idempotent write).
/// </summary>
public sealed class ImpersonationAuditFailureTests(ApiPostgresFixture fixture)
{
    private ImpersonationApi Api => ImpersonationApi.For(fixture);

    [Fact]
    public async Task AuditInsertFails_CommittedWriteStillAnswers201()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var owner = await Api.AdminAsync(AdminRole.Owner);
        var session = await Api.SessionAsync(owner, cook.CookId, write: true);
        var id = cook.CookId.ToString(CultureInfo.InvariantCulture);
        var name = "audit_fail_" + id;

        // Refuse only this cook's impersonation.write rows, so parallel tests are untouched.
        await WithDbAsync(fixture.Services, async db =>
        {
            // Test-only DDL; name and id are numbers made here, not input.
            var function = "CREATE FUNCTION " + name + "() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'audit refused'; END $$;";
            var trigger = "CREATE TRIGGER " + name + " BEFORE INSERT ON audit_log FOR EACH ROW WHEN (NEW.action = 'impersonation.write' AND NEW.cook_id = "
                + id + ") EXECUTE FUNCTION " + name + "();";
            await db.Database.ExecuteSqlRawAsync(function, Ct);
            await db.Database.ExecuteSqlRawAsync(trigger, Ct);
        });
        try
        {
            var dish = await Api.PostAsync(session.Token, "/api/cook/dishes", new { name = "Manti", category = "second_course", price = 30_000 });

            Assert.Equal(HttpStatusCode.Created, dish.Status);
            Assert.True(await WithDbAsync(fixture.Services, db =>
                db.Dishes.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(row => row.CookId == cook.CookId && row.Name == "Manti", Ct)));
            Assert.Empty(await Api.AuditAsync(cook.CookId, "impersonation.write"));
        }
        finally
        {
            await WithDbAsync(fixture.Services, async db =>
            {
                var dropTrigger = "DROP TRIGGER IF EXISTS " + name + " ON audit_log;";
                var dropFunction = "DROP FUNCTION IF EXISTS " + name + "();";
                await db.Database.ExecuteSqlRawAsync(dropTrigger, CancellationToken.None);
                await db.Database.ExecuteSqlRawAsync(dropFunction, CancellationToken.None);
            });
        }
    }
}
