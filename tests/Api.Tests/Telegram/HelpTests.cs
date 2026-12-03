using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using static Oshpazim.Api.Tests.Telegram.TelegramUpdates;

namespace Oshpazim.Api.Tests.Telegram;

/// <summary>SPEC "Buyruqlar": <c>/help</c> on both bots — "Yordam va support kontakti".</summary>
public sealed class HelpTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Help_OnBothBots_GivesTheSupportContact_InTheUsersLanguage()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var uzbek = User(ApiSeed.NextTelegramId());
        var russian = User(ApiSeed.NextTelegramId(), languageCode: "ru");
        using var client = fixture.CreateClient();

        // No support_contact setting: the platform bot is the contact.
        (await PostAsync(client, PlatformBotId(fixture.Services), PlatformSecret(fixture.Services), Text(uzbek, "/help"), Ct)).EnsureSuccessStatusCode();
        (await PostAsync(client, cook.BotId, cook.WebhookSecret, Text(russian, "/help"), Ct)).EnsureSuccessStatusCode();

        var platformHelp = (await Outbox.MessagesAsync(fixture.Factory, PlatformBotId(fixture.Services), uzbek["id"]!.GetValue<long>())).Single();
        var cookHelp = (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, russian["id"]!.GetValue<long>())).Single();
        Assert.Contains($"@{PlatformBotTests.PlatformUsername}", platformHelp.Field("text"), StringComparison.Ordinal);
        Assert.Contains("Support", platformHelp.Field("text"), StringComparison.Ordinal);
        Assert.StartsWith("Меню и заказы", cookHelp.Field("text"), StringComparison.Ordinal);
        Assert.Contains($"@{PlatformBotTests.PlatformUsername}", cookHelp.Field("text"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Help_UsesTheSupportContactSetting()
    {
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            db.Settings.Add(new Setting { Key = "support_contact", Value = "\"@oshpazim_support\"" });
            await db.SaveChangesAsync(Ct);
        }

        try
        {
            var cook = await ApiSeed.SeedCookAsync(fixture.Services);
            var user = User(ApiSeed.NextTelegramId());
            using var client = fixture.CreateClient();

            (await PostAsync(client, cook.BotId, cook.WebhookSecret, Text(user, "/help"), Ct)).EnsureSuccessStatusCode();

            var help = (await Outbox.MessagesAsync(fixture.Factory, cook.BotId, user["id"]!.GetValue<long>())).Single();
            Assert.Contains("@oshpazim_support", help.Field("text"), StringComparison.Ordinal);
        }
        finally
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Settings
                .Where(setting => setting.Key == "support_contact")
                .ExecuteDeleteAsync(CancellationToken.None);
        }
    }
}
