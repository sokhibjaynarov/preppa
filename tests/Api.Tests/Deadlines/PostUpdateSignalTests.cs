using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Menus;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Tests.Deadlines;

/// <summary>
/// A closed menu's group post changes at once, not at the next update round: the close wakes the updater
/// (<c>MenuPostUpdateSignal</c>). The host here updates posts only once an hour, so only the signal can make the
/// edit. It runs the bot workers, so it gets a database of its own: on the shared one its workers would send and edit
/// other tests' posts through its own fake Bot API.
/// </summary>
public sealed class PostUpdateSignalTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MenuClosed_PostEditedWithinTwoSecondsByTheSignal()
    {
        await using var host = await IsolatedHostAsync();
        var services = host.Services;
        var world = await CustomerApi.SeedWorldAsync(services);
        var chatId = await WithDbAsync(services, db => db.TgGroups.IgnoreQueryFilters([TenantFilter.Name])
            .Where(group => group.Id == world.GroupId).Select(group => group.ChatId).SingleAsync(Ct));
        await WithDbAsync(services, async db =>
        {
            db.MenuPosts.Add(new MenuPost
            {
                CookId = world.Cook.CookId, MenuId = world.MenuId, GroupId = world.GroupId, Status = MenuPostStatus.Posted,
                MessageId = 77, PostedAt = DateTimeOffset.UtcNow, LastText = "old", HasPhoto = false,
            });
            return await db.SaveChangesAsync(Ct);
        });
        await WithDbAsync(services, db => db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name]).Where(menu => menu.Id == world.MenuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct));

        Assert.NotNull(Assert.Single(await services.GetRequiredService<CloseDeadlinesJob>().RunOnceAsync([world.Cook.CookId], Ct)).Closed);

        var chat = chatId.ToString(CultureInfo.InvariantCulture);
        var edit = await host.Telegram.WaitForAsync(
            call => call.BotId == world.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == chat,
            TimeSpan.FromSeconds(2));
        Assert.Contains("Qabul yopildi.", edit.Field("text"));
        Assert.Null(edit.Field("reply_markup"));
    }

    /// <summary>A host with bot workers, a one-hour update interval and a fresh database in the shared container.</summary>
    private async Task<ApiFactory> IsolatedHostAsync()
    {
        var name = "signal_" + Guid.NewGuid().ToString("N")[..12];
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER icu ICU_LOCALE 'und'", connection);
            await create.ExecuteNonQueryAsync(Ct);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name }.ConnectionString;
        var host = new ApiFactory(
            connectionString,
            new Dictionary<string, string?>
            {
                ["Database:ApplyMigrationsOnStartup"] = "true",
                ["MenuPosts:UpdateInterval"] = TimeSpan.FromHours(1).ToString("c", CultureInfo.InvariantCulture),
            },
            botWorkers: true);
        _ = host.Services; // starts the host: migrations, workers
        return host;
    }

    private static async Task<T> WithDbAsync<T>(IServiceProvider services, Func<OshpazimDbContext, Task<T>> work)
    {
        await using var scope = services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
