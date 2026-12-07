using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Outbox;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// Step 10 (weekly debt reminders go out to many customers at once): a Telegram 429 is honoured. A short
/// <c>retry_after</c> is waited out by the gateway; a long one (beyond the gateway's limit) leaves the message pending
/// until <c>retry_after</c> has passed, never failed and never sent early. A 403 or another 4xx stays final.
/// </summary>
public sealed class OutboxRetryAfterTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task ShortRetryAfter_WaitsItOut_ThenDeliversOnce()
    {
        var (world, customer) = await SeedAsync();
        fixture.Factory.Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 2));

        var watch = Stopwatch.StartNew();
        var id = await SendAsync(world.Cook.BotId, customer.TelegramId);
        await Outbox.DrainedAsync(Services, customer.TelegramId);

        Assert.True(watch.Elapsed >= TimeSpan.FromSeconds(1.9), $"Sent again after {watch.Elapsed}.");
        Assert.Equal(2, Calls(world.Cook.BotId, customer.TelegramId));
        var message = await ReadAsync(id);
        Assert.NotNull(message.SentAt);
        Assert.Null(message.FailedAt);
    }

    [Fact]
    public async Task LongRetryAfter_StaysPendingUntilThen_NotFailed_ThenDeliversOnce()
    {
        var (world, customer) = await SeedAsync();
        fixture.Factory.Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.TooManyRequests(retryAfter: 120));

        var before = DateTimeOffset.UtcNow;
        var id = await SendAsync(world.Cook.BotId, customer.TelegramId);
        var message = await WaitAsync(id, row => row.Attempts >= 1);

        Assert.Null(message.FailedAt);
        Assert.Null(message.SentAt);
        Assert.True(message.NextAttemptAt >= before.AddSeconds(119), $"Next attempt at {message.NextAttemptAt:O}, asked {before.AddSeconds(120):O}.");
        await Task.Delay(TimeSpan.FromSeconds(3), Ct); // a few sender rounds: nothing is sent early
        Assert.Equal(1, Calls(world.Cook.BotId, customer.TelegramId));

        // retry_after has passed (moved by hand): it goes out once.
        await WithDbAsync(db => db.OutboxMessages.Where(row => row.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, DateTimeOffset.UtcNow), Ct));
        Services.GetRequiredService<OutboxSignal>().Notify();
        await Outbox.DrainedAsync(Services, customer.TelegramId);
        Assert.Equal(2, Calls(world.Cook.BotId, customer.TelegramId));
        Assert.NotNull((await ReadAsync(id)).SentAt);
    }

    [Fact]
    public async Task Forbidden_TurnsMessagingOff_AndIsFinal()
    {
        var (world, customer) = await SeedAsync();
        fixture.Factory.Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));

        var id = await SendAsync(world.Cook.BotId, customer.TelegramId);
        await Outbox.DrainedAsync(Services, customer.TelegramId);

        Assert.NotNull((await ReadAsync(id)).FailedAt);
        Assert.Equal(1, Calls(world.Cook.BotId, customer.TelegramId));
        Assert.False(await WithDbAsync(db => db.CookCustomers.IgnoreQueryFilters()
            .Where(row => row.Id == customer.ProfileId).Select(row => row.CanMessage).SingleAsync(Ct)));
    }

    [Fact]
    public async Task OtherClientError_IsFinal_WithoutRetry()
    {
        var (world, customer) = await SeedAsync();
        fixture.Factory.Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.Error(400, "Bad Request: chat not found"));

        var id = await SendAsync(world.Cook.BotId, customer.TelegramId);
        await Outbox.DrainedAsync(Services, customer.TelegramId);

        var message = await ReadAsync(id);
        Assert.NotNull(message.FailedAt);
        Assert.Equal(1, message.Attempts);
        Assert.Equal(1, Calls(world.Cook.BotId, customer.TelegramId));
    }

    [Theory]
    [InlineData(403, "Forbidden: bot was blocked by the user")]
    [InlineData(400, "Bad Request: chat not found")]
    [InlineData(401, "Unauthorized")]
    public async Task CustomerMessageRefused_NeverMovesToThePlatformBot_AndTheCooksAccessIsUntouched(int code, string description)
    {
        // A customer who blocked the cook's bot is not "the cook cannot be reached": no fallback row, no platform
        // message, cook_chat_access stays on (SPEC "Oshpazga xabarlar qaysi botdan", error classification).
        var (world, customer) = await SeedAsync();
        var platformId = TelegramUpdates.PlatformBotId(Services);
        fixture.Factory.Telegram.Enqueue(world.Cook.BotId, "sendMessage", FakeTelegramResponse.Error(code, description));

        var id = await SendAsync(world.Cook.BotId, customer.TelegramId);
        await Outbox.DrainedAsync(Services, customer.TelegramId);

        var row = await ReadAsync(id);
        Assert.Equal(world.Cook.BotId, row.BotId);
        Assert.NotNull(row.FailedAt);
        Assert.Equal(0, Calls(platformId, customer.TelegramId));
        Assert.True(await WithDbAsync(db => db.CookBots.IgnoreQueryFilters()
            .Where(bot => bot.BotId == world.Cook.BotId).Select(bot => bot.CookChatAccess).SingleAsync(Ct)));
    }

    private async Task<(CustomerWorld World, SeededCustomer Customer)> SeedAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: true);
        return (world, customer);
    }

    private int Calls(long botId, long chatId) =>
        fixture.Factory.Telegram.CallsTo(botId, "sendMessage").Count(call => call.Field("chat_id") == chatId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private async Task<long> SendAsync(long botId, long chatId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        scope.ServiceProvider.GetRequiredService<BotOutbox>().Send(botId, chatId, "Eslatma");
        await db.SaveChangesAsync(Ct);
        scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        return await db.OutboxMessages.Where(row => row.ChatId == chatId).MaxAsync(row => row.Id, Ct);
    }

    private Task<OutboxMessage> ReadAsync(long id) =>
        WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(row => row.Id == id, Ct));

    private async Task<OutboxMessage> WaitAsync(long id, Func<OutboxMessage, bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            var message = await ReadAsync(id);
            if (done(message))
            {
                return message;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Message {id}: attempts {message.Attempts}, error {message.LastError}.");
            await Task.Delay(50, Ct);
        }
    }

    private async Task<T> WithDbAsync<T>(Func<OshpazimDbContext, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<OshpazimDbContext>());
    }
}
