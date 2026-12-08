using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Tests.Shared;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>
/// SPEC "Telegram bot" → "Til" and "Buyruqlar" (<c>/language</c> on both bots): the picker saves <c>users.language</c>,
/// every later bot text follows it, the saved language wins over Telegram's, and the platform bot's <c>/start</c> asks the
/// language before the welcome for someone new whose Telegram language is neither Uzbek nor Russian.
/// </summary>
public sealed class BotLanguageTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    private long PlatformId => PlatformBotId(fixture.Services);

    [Fact]
    public async Task Language_OnThePlatformBot_SavesThePick_AndLaterTextsFollowIt()
    {
        var user = User(ApiSeed.NextTelegramId());
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();

        await DeliverToPlatformAsync(client, Text(user, "/language"));
        var prompt = (await PlatformMessagesAsync(telegramId)).Single();
        Assert.Equal(Standard("platform.language_prompt", Language.Uz), prompt.Field("text"));
        Assert.Equal(["lang:uz", "lang:ru", "lang:en"], CallbackData(prompt, row: 0));
        Assert.Equal(["O'zbekcha", "Русский", "English"], ButtonTexts(prompt, row: 0));
        Assert.Null(await LanguageOfAsync(telegramId));

        await DeliverToPlatformAsync(client, Callback(user, "lang:ru"));
        Assert.Equal(Language.Ru, await LanguageOfAsync(telegramId));
        var afterPick = await PlatformMessagesAsync(telegramId);
        Assert.Equal(Standard("platform.language_saved", Language.Ru), afterPick[1].Field("text"));
        // Not a cook, not registering, not an admin: the welcome comes back in the new language, without the picker.
        Assert.Equal(Standard("platform.welcome", Language.Ru), afterPick[2].Field("text"));
        Assert.Single(Rows(afterPick[2]));
        Assert.Equal(["reg:"], CallbackData(afterPick[2], row: 0));
        Assert.NotEmpty(Api.CallsTo(PlatformId, "answerCallbackQuery"));

        // Telegram still says "uz": the saved language wins.
        await DeliverToPlatformAsync(client, Text(user, "/help"));
        Assert.StartsWith(Prefix(Standard("platform.help", Language.Ru)), (await PlatformMessagesAsync(telegramId))[^1].Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_SavedLanguage_WinsOverTelegrams()
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: "uz");
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();
        await DeliverToPlatformAsync(client, Callback(user, "lang:ru"));
        var before = (await PlatformMessagesAsync(telegramId)).Count;

        await DeliverToPlatformAsync(client, Text(user, "/start"));

        var welcome = (await PlatformMessagesAsync(telegramId))[before];
        Assert.Equal(Standard("platform.welcome", Language.Ru), welcome.Field("text"));
        Assert.Single(Rows(welcome));
    }

    [Fact]
    public async Task Start_ForAnotherTelegramLanguage_AsksTheLanguageFirst_ThenWelcomesInIt_KeepingTheSource()
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: "en");
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();

        await DeliverToPlatformAsync(client, Text(user, "/start src_landing"));

        // Only the three-language question: no Uzbek welcome the person may not read (Telegram "en" is not picked for them).
        var prompt = (await PlatformMessagesAsync(telegramId)).Single();
        Assert.Equal(Standard("platform.language_prompt", Language.Uz), prompt.Field("text"));
        Assert.Single(Rows(prompt));
        Assert.Equal(["lang:uz:landing", "lang:ru:landing", "lang:en:landing"], CallbackData(prompt, row: 0));
        Assert.Null(await LanguageOfAsync(telegramId));

        await DeliverToPlatformAsync(client, Callback(user, "lang:ru:landing"));

        var messages = await PlatformMessagesAsync(telegramId);
        Assert.Equal(3, messages.Count);
        Assert.Equal(Standard("platform.language_saved", Language.Ru), messages[1].Field("text"));
        Assert.Equal(Standard("platform.welcome", Language.Ru), messages[2].Field("text"));
        Assert.Single(Rows(messages[2]));
        Assert.Equal(["reg:landing"], CallbackData(messages[2], row: 0));
    }

    /// <summary>
    /// Step 18: English only when picked. Someone whose Telegram speaks English is asked (three buttons); <c>lang:en</c>
    /// saves <c>users.language = en</c> and the welcome and later texts come in English.
    /// </summary>
    [Fact]
    public async Task Pick_English_SavesIt_AndTheWelcomeAndLaterTextsAreEnglish()
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: "en");
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();
        await DeliverToPlatformAsync(client, Text(user, "/start src_landing"));
        Assert.Null(await LanguageOfAsync(telegramId));

        await DeliverToPlatformAsync(client, Callback(user, "lang:en:landing"));

        Assert.Equal(Language.En, await LanguageOfAsync(telegramId));
        var messages = await PlatformMessagesAsync(telegramId);
        Assert.Equal(3, messages.Count);
        Assert.Equal("Language: English. Messages will now come in English.", messages[1].Field("text"));
        Assert.Equal(Standard("platform.welcome", Language.En), messages[2].Field("text"));
        Assert.StartsWith("Hello! This is Oshpazim", messages[2].Field("text"), StringComparison.Ordinal);
        Assert.Equal(["reg:landing"], CallbackData(messages[2], row: 0));
        Assert.Equal(["I'm a cook"], ButtonTexts(messages[2], row: 0));

        await DeliverToPlatformAsync(client, Text(user, "/language"));
        var prompt = (await PlatformMessagesAsync(telegramId))[^1];
        Assert.Equal(["O'zbekcha", "Русский", "English"], ButtonTexts(prompt, row: 0));
    }

    [Fact]
    public async Task Pick_English_OnACookBot_SavesIt()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var customer = User(ApiSeed.NextTelegramId(), languageCode: "ru");
        var telegramId = customer["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();

        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Callback(customer, "lang:en"));

        Assert.Equal(Language.En, await LanguageOfAsync(telegramId));
        Assert.Equal(
            Standard("bot.language_saved", Language.En),
            (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId))[^1].Field("text"));
    }

    [Fact]
    public async Task Start_AfterThePick_WelcomesAtOnce_WithoutAskingAgain()
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: "en");
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();
        await DeliverToPlatformAsync(client, Text(user, "/start"));
        await DeliverToPlatformAsync(client, Callback(user, "lang:ru"));
        var before = (await PlatformMessagesAsync(telegramId)).Count;

        await DeliverToPlatformAsync(client, Text(user, "/start"));

        var messages = await PlatformMessagesAsync(telegramId);
        Assert.Equal(before + 1, messages.Count);
        Assert.Equal(Standard("platform.welcome", Language.Ru), messages[^1].Field("text"));
        Assert.Equal(["reg:"], CallbackData(messages[^1], row: 0));
        Assert.Single(Rows(messages[^1]));
    }

    [Theory]
    [InlineData("uz", Language.Uz)]
    [InlineData("ru", Language.Ru)]
    [InlineData("ru-RU", Language.Ru)]
    [InlineData("UZ", Language.Uz)]
    public async Task Start_ForASpokenTelegramLanguage_WelcomesAtOnce(string languageCode, Language expected)
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: languageCode);
        using var client = fixture.CreateClient();

        await DeliverToPlatformAsync(client, Text(user, "/start"));

        var welcome = (await PlatformMessagesAsync(user["id"]!.GetValue<long>())).Single();
        Assert.Equal(Standard("platform.welcome", expected), welcome.Field("text"));
        Assert.Single(Rows(welcome));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pt-br")]
    public async Task Start_WithoutASpokenTelegramLanguage_AsksTheLanguage(string? languageCode)
    {
        var user = User(ApiSeed.NextTelegramId(), languageCode: languageCode);
        using var client = fixture.CreateClient();

        await DeliverToPlatformAsync(client, Text(user, "/start"));

        var prompt = (await PlatformMessagesAsync(user["id"]!.GetValue<long>())).Single();
        Assert.Equal(Standard("platform.language_prompt", Language.Uz), prompt.Field("text"));
        Assert.Equal(["lang:uz", "lang:ru", "lang:en"], CallbackData(prompt, row: 0));
    }

    [Fact]
    public async Task Pick_DuringRegistration_RepeatsTheQuestion_AndTheNextOneFollows()
    {
        var user = User(ApiSeed.NextTelegramId());
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();
        await DeliverToPlatformAsync(client, Text(user, "/start"));
        await DeliverToPlatformAsync(client, Callback(user, "reg:"));
        Assert.Equal(Standard("platform.ask_name", Language.Uz), (await PlatformMessagesAsync(telegramId))[^1].Field("text"));

        await DeliverToPlatformAsync(client, Callback(user, "lang:ru"));
        var messages = await PlatformMessagesAsync(telegramId);
        Assert.Equal(Standard("platform.language_saved", Language.Ru), messages[^2].Field("text"));
        Assert.Equal(Standard("platform.ask_name", Language.Ru), messages[^1].Field("text"));

        await DeliverToPlatformAsync(client, Text(user, "Malika opa"));
        Assert.Equal(Standard("platform.ask_phone", Language.Ru), (await PlatformMessagesAsync(telegramId))[^1].Field("text"));
    }

    [Fact]
    public async Task Pick_ByACook_OnlyConfirms_AndChangesTheCooksLanguage()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var owner = User(cook.OwnerTelegramId);
        using var client = fixture.CreateClient();

        await DeliverToPlatformAsync(client, Callback(owner, "lang:ru"));

        var messages = await PlatformMessagesAsync(cook.OwnerTelegramId);
        Assert.Equal(Standard("platform.language_saved", Language.Ru), messages.Single().Field("text"));
        // The cook's panel and notification language is the owner's users.language (Mini App "Sozlamalar").
        Assert.Equal(Language.Ru, await LanguageOfAsync(cook.OwnerTelegramId));
    }

    [Theory]
    [InlineData("lang:fr")]
    [InlineData("lang:EN")]
    [InlineData("lang:")]
    [InlineData("lang")]
    [InlineData("lang:RU")]
    public async Task UnknownLanguageCallback_ChangesNothing(string data)
    {
        var user = User(ApiSeed.NextTelegramId());
        var telegramId = user["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        await DeliverToPlatformAsync(client, Callback(user, data));
        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Callback(user, data));

        Assert.Null(await LanguageOfAsync(telegramId));
        Assert.Empty(await PlatformMessagesAsync(telegramId));
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId));
    }

    [Fact]
    public async Task Language_OnACookBot_SavesThePick_AndTheBotsTextsFollowIt()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var customer = User(ApiSeed.NextTelegramId());
        var telegramId = customer["id"]!.GetValue<long>();
        using var client = fixture.CreateClient();

        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Text(customer, "/language"));
        var prompt = (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId)).Single();
        Assert.Equal(Standard("bot.language_prompt", Language.Uz), prompt.Field("text"));
        Assert.Equal(["lang:uz", "lang:ru", "lang:en"], CallbackData(prompt, row: 0));

        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Callback(customer, "lang:ru"));
        Assert.Equal(Language.Ru, await LanguageOfAsync(telegramId));
        Assert.Equal(
            Standard("bot.language_saved", Language.Ru),
            (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId))[^1].Field("text"));
        Assert.NotEmpty(Api.CallsTo(cook.BotId, "answerCallbackQuery"));

        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Text(customer, "/start"));
        Assert.StartsWith(
            Prefix(Standard("bot.start", Language.Ru)),
            (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId))[^1].Field("text"),
            StringComparison.Ordinal);

        // Back to Uzbek: the same row changes again.
        await DeliverAsync(client, cook.BotId, cook.WebhookSecret, Callback(customer, "lang:uz"));
        Assert.Equal(Language.Uz, await LanguageOfAsync(telegramId));
        Assert.Equal(
            Standard("bot.language_saved", Language.Uz),
            (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, telegramId))[^1].Field("text"));
    }

    [Fact]
    public void PlatformBotCommands_IncludeLanguage_InBothLanguages()
    {
        var menus = Api.CallsTo(PlatformId, "setMyCommands");
        Assert.True(menus.Count >= 2);
        foreach (var code in new string?[] { null, "ru" })
        {
            var menu = menus.Last(call => call.Field("language_code") == code);
            Assert.Contains("language", menu.Json("commands")!.AsArray().Select(command => command!["command"]!.GetValue<string>()));
        }
    }

    [Fact]
    public void TryParse_ReadsUzRuAndEn_WithAnOptionalSource()
    {
        Assert.True(BotLanguage.TryParse("lang:uz", out var uz, out var none));
        Assert.Equal((Language.Uz, (string?)null), (uz, none));
        Assert.True(BotLanguage.TryParse("lang:ru:landing", out var ru, out var source));
        Assert.Equal((Language.Ru, "landing"), (ru, source));
        Assert.True(BotLanguage.TryParse("lang:ru:", out _, out var empty));
        Assert.Null(empty);
        Assert.False(BotLanguage.TryParse("reg:landing", out _, out _));
        Assert.True(BotLanguage.TryParse("lang:en:landing", out var en, out var enSource));
        Assert.Equal((Language.En, "landing"), (en, enSource));
        Assert.False(BotLanguage.TryParse("lang:fr:landing", out _, out var dropped));
        Assert.Null(dropped);
    }

    private async Task DeliverToPlatformAsync(HttpClient client, JsonObject update) =>
        await DeliverAsync(client, PlatformId, PlatformSecret(fixture.Services), update);

    private static async Task DeliverAsync(HttpClient client, long botId, string secret, JsonObject update) =>
        (await PostAsync(client, botId, secret, update, Ct)).EnsureSuccessStatusCode();

    private Task<IReadOnlyList<TelegramCall>> PlatformMessagesAsync(long telegramId) =>
        Outbox.MessagesAsync(fixture.Factory, PlatformId, telegramId);

    private async Task<Language?> LanguageOfAsync(long telegramId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Users.IgnoreQueryFilters()
            .Where(user => user.TelegramUserId == telegramId)
            .Select(user => (Language?)user.Language)
            .SingleOrDefaultAsync(Ct);
    }

    private static string Standard(string key, Language language)
    {
        Assert.True(DefaultTemplates.TryGet(key, language, out var text), key);
        return text;
    }

    /// <summary>The text up to its first placeholder.</summary>
    private static string Prefix(string text)
    {
        var brace = text.IndexOf('{', StringComparison.Ordinal);
        return brace < 0 ? text : text[..brace];
    }

    private static JsonArray Rows(TelegramCall message) => message.Json("reply_markup")!["inline_keyboard"]!.AsArray();

    private static string[] CallbackData(TelegramCall message, int row) =>
        [.. Rows(message)[row]!.AsArray().Select(button => button!["callback_data"]!.GetValue<string>())];

    private static string[] ButtonTexts(TelegramCall message, int row) =>
        [.. Rows(message)[row]!.AsArray().Select(button => button!["text"]!.GetValue<string>())];
}
