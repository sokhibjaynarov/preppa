using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Schema;

/// <summary>Constraints the database itself enforces, whatever the application code does.</summary>
public sealed class ConstraintTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CookGraph_SeedsWithoutErrors()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await using var db = fixture.CreateContext(cookId: null);
        foreach (var row in graph.Rows)
        {
            Assert.True(await DbAssert.ExistsIgnoringFiltersAsync(db, row, Ct), $"{row.Entity.Name} {row.Id} is missing");
        }
    }

    [Fact]
    public async Task MessageTemplates_SharedTemplateWithSameKeyAndLang_IsRejected()
    {
        var key = $"shared_{CookGraph.NewToken()}";
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Uz, Text = "Salom" });
            await db.SaveChangesAsync(Ct);
        }

        await using var second = fixture.CreateContext(cookId: null);
        second.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Uz, Text = "Assalomu alaykum" });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => second.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task OptionalCompositeReference_CanBeNull()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        long newProfileId;
        await using (var db = fixture.CreateContext(cookId: null))
        {
            // Insert with the nullable part of (office_id, cook_id) left null.
            var user = CookGraph.NewUser("Dilshod");
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            var profile = new CookCustomer { CookId = graph.CookId, UserId = user.Id, OfficeId = null };
            db.CookCustomers.Add(profile);

            // Sever an existing reference: only office_id may become null, never cook_id.
            var existing = await db.CookCustomers.IgnoreQueryFilters()
                .SingleAsync(c => c.Id == graph.CookCustomerId, Ct);
            existing.OfficeId = null;
            await db.SaveChangesAsync(Ct);
            newProfileId = profile.Id;
        }

        await using var check = fixture.CreateContext(cookId: null);
        var saved = await check.CookCustomers.IgnoreQueryFilters()
            .Where(c => c.Id == newProfileId || c.Id == graph.CookCustomerId)
            .ToListAsync(Ct);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, c => Assert.Null(c.OfficeId));
        Assert.All(saved, c => Assert.Equal(graph.CookId, c.CookId));
    }
}
