using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Views;

namespace Oshpazim.Infrastructure.Tests.Tenancy;

/// <summary>
/// Cook A and cook B, each with a row in every cook-owned table, plus a user who is a customer
/// of both and a shared message template. Read-only for the tests that use it.
/// </summary>
public sealed class IsolationFixture(PostgresFixture postgres) : IAsyncLifetime
{
    public PostgresFixture Postgres => postgres;

    public CookGraph A { get; private set; } = null!;

    public CookGraph B { get; private set; } = null!;

    /// <summary>A user with a customer profile at both A and B.</summary>
    public long SharedUserId { get; private set; }

    /// <summary>A template with cook_id NULL (the shared default).</summary>
    public long SharedTemplateId { get; private set; }

    public async ValueTask InitializeAsync()
    {
        A = await CookGraph.SeedAsync(postgres, CancellationToken.None);
        B = await CookGraph.SeedAsync(postgres, CancellationToken.None);

        await using var db = postgres.CreateContext(cookId: null);
        var shared = CookGraph.NewUser("Umida");
        db.Users.Add(shared);
        await db.SaveChangesAsync();

        var template = new MessageTemplate { Key = $"shared_{CookGraph.NewToken()}", Lang = Language.Uz, Text = "Salom" };
        db.CookCustomers.AddRange(
            new CookCustomer { CookId = A.CookId, UserId = shared.Id },
            new CookCustomer { CookId = B.CookId, UserId = shared.Id });
        db.MessageTemplates.Add(template);
        await db.SaveChangesAsync();

        // v_cook_daily_stats only shows the seeded orders after a refresh.
        await db.Database.ExecuteSqlRawAsync(CookDailyStatsView.RefreshSql);

        SharedUserId = shared.Id;
        SharedTemplateId = template.Id;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
