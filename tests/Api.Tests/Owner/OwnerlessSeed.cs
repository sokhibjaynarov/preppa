using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// PR1 (cook handover): an ownerless cook, the state an admin-made cook is in until it is handed over. Raw SQL on
/// purpose: it is the database shape (owner_user_id NULL) the code must survive, whoever set it.
/// </summary>
internal static class OwnerlessSeed
{
    public static Task MakeOwnerlessAsync(IServiceProvider services, long cookId) =>
        StatsSeed.WithDbAsync(services, db => db.Database.ExecuteSqlAsync(
            $"UPDATE cooks SET owner_user_id = NULL WHERE id = {cookId}", StatsSeed.Ct));

    public static Task<bool> IsOwnerlessAsync(IServiceProvider services, long cookId) =>
        StatsSeed.WithDbAsync(services, db => db.Database
            .SqlQuery<bool>($"SELECT owner_user_id IS NULL AS \"Value\" FROM cooks WHERE id = {cookId}")
            .SingleAsync(StatsSeed.Ct));

    public static Task<int> CountByNameAsync(IServiceProvider services, string name) =>
        StatsSeed.WithDbAsync(services, db => db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM cooks WHERE display_name = {name}")
            .SingleAsync(StatsSeed.Ct));

    public static string UniqueName(string prefix) => $"{prefix} {ApiSeed.NextTelegramId() % 1_000_000}";
}
