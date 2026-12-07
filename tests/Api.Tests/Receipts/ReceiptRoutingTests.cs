using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Api.Tests.Receipts;

/// <summary>
/// Cook-facing receipt notices go through <c>CookMessenger</c> (SPEC "Oshpazga xabarlar qaysi botdan");
/// customer-facing confirm and reject messages stay on the cook's bot, with no fallback and no cook hint.
/// </summary>
public sealed class ReceiptRoutingTests(ApiPostgresFixture fixture)
{
    private long PlatformId => TelegramUpdates.PlatformBotId(fixture.Services);

    [Fact]
    public async Task Upload_CookWhoPressedStart_GetsItFromTheirOwnBot_WithThePlatformBotAsFallback()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture);
        await w.UploadOkAsync();

        var row = Assert.Single(await w.CookOutboxAsync(), message => IsReceiptNotice(message, w.OrderId));
        Assert.Equal(w.World.Cook.BotId, row.BotId);
        Assert.Equal(PlatformId, row.FallbackBotId);
        Assert.DoesNotContain(await w.CookOutboxAsync(), message => message.BotId == PlatformId);
    }

    [Fact]
    public async Task Upload_CookWhoHasNotPressedStart_GetsItFromThePlatformBot_WithTheStartHint()
    {
        using var w = await ReceiptWorld.CreateAsync(fixture, cookChatAccess: false);
        await w.UploadOkAsync();

        var rows = await w.CookOutboxAsync();
        var notice = Assert.Single(rows, message => IsReceiptNotice(message, w.OrderId));
        Assert.Equal(PlatformId, notice.BotId);
        Assert.Null(notice.FallbackBotId);
        var hint = Assert.Single(rows, row => (row.Payload ?? "").Contains("Xabarlar endi @", StringComparison.Ordinal));
        Assert.Equal(PlatformId, hint.BotId);
        Assert.Null(hint.FallbackBotId);
        Assert.DoesNotContain(rows, row => row.BotId == w.World.Cook.BotId);
    }

    [Fact]
    public async Task ConfirmAndReject_MessageTheCustomerFromTheCookBot_WithoutAFallbackOrACookHint()
    {
        using var confirmed = await ReceiptWorld.CreateAsync(fixture);
        var accepted = await confirmed.UploadOkAsync();
        (await confirmed.ConfirmAsync(accepted.Id)).Dispose();

        var confirm = Assert.Single(await confirmed.CustomerOutboxAsync());
        Assert.Equal(confirmed.World.Cook.BotId, confirm.BotId);
        Assert.Null(confirm.FallbackBotId);
        Assert.Contains("qabul qilindi", confirm.Payload, StringComparison.Ordinal);
        Assert.Single(await confirmed.CookOutboxAsync(), message => IsReceiptNotice(message, confirmed.OrderId));

        using var rejected = await ReceiptWorld.CreateAsync(fixture);
        var refused = await rejected.UploadOkAsync();
        (await rejected.RejectAsync(refused.Id, "summa mos emas")).Dispose();

        var reject = Assert.Single(await rejected.CustomerOutboxAsync());
        Assert.Equal(rejected.World.Cook.BotId, reject.BotId);
        Assert.Null(reject.FallbackBotId);
        Assert.Contains("qabul qilmadi", reject.Payload, StringComparison.Ordinal);
        Assert.Contains("summa mos emas", reject.Payload, StringComparison.Ordinal);
        Assert.Single(await rejected.CookOutboxAsync(), message => IsReceiptNotice(message, rejected.OrderId));
    }

    private static bool IsReceiptNotice(OutboxMessage row, long orderId) =>
        (row.Payload ?? "").Contains($"#{orderId}", StringComparison.Ordinal)
        && (row.Payload ?? "").Contains("cheki keldi", StringComparison.Ordinal);
}
