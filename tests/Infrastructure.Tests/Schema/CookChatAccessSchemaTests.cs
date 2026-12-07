namespace Oshpazim.Infrastructure.Tests.Schema;

/// <summary>
/// SPEC "Telegram bot" → "Oshpazga xabarlar qaysi botdan": whether the cook's own bot may write to the cook
/// (<c>cook_bots.cook_chat_access</c>, false until the cook writes to it), the daily hint's time, and the outbox row's
/// fallback bot (the platform bot a cook message moves to on a refusal or used-up attempts).
/// </summary>
public sealed class CookChatAccessSchemaTests(PostgresFixture fixture)
{
    private readonly SchemaCatalog _catalog = new(fixture.ConnectionString);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CookBots_HaveChatAccessFalseByDefault_AndItsTimes()
    {
        var columns = (await _catalog.ColumnsAsync(Ct)).Where(column => column.Table == "cook_bots").ToDictionary(column => column.Column);

        Assert.Equal(new DbColumn("cook_bots", "cook_chat_access", "boolean", false, "false"), columns["cook_chat_access"]);
        Assert.Equal(new DbColumn("cook_bots", "cook_chat_access_at", "timestamp with time zone", true, null), columns["cook_chat_access_at"]);
        Assert.Equal(new DbColumn("cook_bots", "cook_start_hint_at", "timestamp with time zone", true, null), columns["cook_start_hint_at"]);
    }

    [Fact]
    public async Task OutboxMessages_HaveANullableFallbackBot()
    {
        var column = Assert.Single(await _catalog.ColumnsAsync(Ct), column => column is { Table: "outbox_messages", Column: "fallback_bot_id" });

        Assert.Equal(new DbColumn("outbox_messages", "fallback_bot_id", "bigint", true, null), column);
    }
}
