using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Admin.HandoverSeed;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// SPEC "Landing", "Hujjatlar": once the privacy policy is published (<c>Telegram:PrivacyUrl</c>), the platform bot links to
/// it where it asks for a phone: in a cook's registration and in the handover of a cook. The shared host has no such
/// setting, as before the publication. Both hosts' messages leave through the shared host's outbox sender.
/// </summary>
public sealed class PrivacyLinkTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Standard(string key, Language language)
    {
        Assert.True(DefaultTemplates.TryGet(key, language, out var text), key);
        return text;
    }

    private static ApiFactory Published(string connectionString, string page = "https://preppa.example/privacy/") =>
        new(connectionString, new Dictionary<string, string?> { ["Telegram:PrivacyUrl"] = page });

    /// <summary>What the person is told where the phone is asked: the last message, which carries the "send my phone" button.</summary>
    private async Task<string> QuestionAsync(ApiFactory host, params JsonObject[] updates)
    {
        using var client = host.CreateClient();
        foreach (var update in updates)
        {
            using var response = await PostAsync(client, PlatformBotId(host.Services), PlatformSecret(host.Services), update, Ct);
            response.EnsureSuccessStatusCode();
        }

        var from = (updates[^1]["message"] ?? updates[^1]["callback_query"])!["from"]!["id"]!.GetValue<long>();
        var question = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId(host.Services), from))[^1];
        Assert.True(question.Json("reply_markup")!["keyboard"]![0]![0]!["request_contact"]!.GetValue<bool>());
        return question.Field("text")!;
    }

    private Task<string> RegistrationQuestionAsync(ApiFactory host, string language)
    {
        var cook = User(ApiSeed.NextTelegramId());
        return QuestionAsync(
            host, Text(cook, "/start"), Callback(cook, "lang:" + language), Callback(cook, "reg:"), Text(cook, "Malika opa oshxonasi"));
    }

    private async Task<(string Question, string CookName)> HandoverQuestionAsync(ApiFactory host, string language)
    {
        var (cookId, name) = await OwnerlessCookAsync(fixture);
        var link = await LinkAsync(fixture, cookId);
        var person = User(ApiSeed.NextTelegramId(), "Dilnoza");
        return (await QuestionAsync(host, Text(person, "/start h_" + link.Token), Callback(person, "lang:" + language)), name);
    }

    [Theory]
    [InlineData("uz", Language.Uz, "Maxfiylik siyosati: https://preppa.example/privacy/")]
    [InlineData("ru", Language.Ru, "Политика конфиденциальности: https://preppa.example/ru/privacy/")]
    [InlineData("en", Language.En, "Privacy policy: https://preppa.example/en/privacy/")]
    public async Task ThePhone_IsAskedWithTheLinkToThePolicy_InThePersonsLanguage(string code, Language language, string line)
    {
        await using var published = Published(fixture.ConnectionString);

        Assert.Equal(Standard("platform.ask_phone", language) + "\n\n" + line, await RegistrationQuestionAsync(published, code));

        var (welcome, cookName) = await HandoverQuestionAsync(published, code);
        Assert.Equal(
            Standard("platform.handover_welcome", language).Replace("{name}", cookName, StringComparison.Ordinal) + "\n\n" + line, welcome);
    }

    [Fact]
    public async Task WhileThePolicyIsNotPublished_ThePhoneIsAskedWithoutALink()
    {
        Assert.Equal(Standard("platform.ask_phone", Language.Uz), await RegistrationQuestionAsync(fixture.Factory, "uz"));

        var (welcome, cookName) = await HandoverQuestionAsync(fixture.Factory, "uz");
        Assert.Equal(Standard("platform.handover_welcome", Language.Uz).Replace("{name}", cookName, StringComparison.Ordinal), welcome);
    }

    [Theory]
    [InlineData("/privacy/")]
    [InlineData("http://preppa.example/privacy/")]
    [InlineData("https://preppa.example/privacy/?from=bot")]
    public async Task AnAddressThatIsNotAPage_StopsTheStart(string page)
    {
        await using var host = Published(UnreachablePostgres.ConnectionString(), page);

        var exception = Assert.Throws<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("Telegram:PrivacyUrl", exception.Message, StringComparison.Ordinal);
    }
}
