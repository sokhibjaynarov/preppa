using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Auth;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Telegram.TelegramUpdates;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// SPEC "Oshpaz botini yaratish" steps 5–7: each set-up step has its own state and is retried until it succeeds;
/// the webhook comes first; profile text is checked against Telegram's limits when it is entered; writes on one bot run
/// one at a time. A slow Telegram: <see cref="BotProvisioningTests"/>.
/// </summary>
public sealed class BotSetupTests(ApiPostgresFixture fixture)
{
    private static readonly BotSetupStepKind[] AllSteps =
    [
        BotSetupStepKind.Webhook, BotSetupStepKind.Name, BotSetupStepKind.Description, BotSetupStepKind.ShortDescription,
        BotSetupStepKind.Photo, BotSetupStepKind.Commands, BotSetupStepKind.MenuButton, BotSetupStepKind.Settings,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakeTelegramApi Api => fixture.Factory.Telegram;

    [Fact]
    public async Task EveryStep_IsRecordedSeparately_AndTheBotIsSyncedWhenAllAreDone()
    {
        var (_, botId) = await CreateBotAsync("steps_bot");

        var bot = await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);

        var steps = await StepsAsync(bot.Id);
        Assert.Equal(AllSteps.Order(), steps.Select(step => step.Kind).Order());
        Assert.All(steps, step => Assert.NotNull(step.DoneAt));
    }

    [Fact]
    public async Task WebhookIsSetFirst()
    {
        var (_, botId) = await CreateBotAsync("webhook_first_bot");

        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);

        Assert.Equal("setWebhook", Api.Calls.First(call => call.BotId == botId).Method);
    }

    [Fact]
    public async Task ProfilePhoto429_IsRetriedWithTheWholePhoto()
    {
        // C4: the retry must not send a stream the first attempt already read to the end.
        var (_, botId) = await CreateBotAsync("photo_retry_bot", script: id =>
            Api.Enqueue(id, "setMyProfilePhoto", FakeTelegramResponse.TooManyRequests(1)));

        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);

        var uploads = Api.CallsTo(botId, "setMyProfilePhoto");
        Assert.Equal(2, uploads.Count);
        var first = Assert.Single(uploads[0].FileContents);
        Assert.True(first.Length > 100);
        Assert.Equal(first, Assert.Single(uploads[1].FileContents));
    }

    /// <summary>SPEC acceptance: the registration photo is copied to R2 as 800 px WebP; the bot photo is set from R2.</summary>
    [Fact]
    public async Task RegistrationPhoto_IsCopiedToR2As800pxWebp_AndTheBotPhotoComesFromIt()
    {
        var (cook, botId) = await CreateBotAsync("photo_r2_bot");

        await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);

        var key = await PhotoKeyAsync(cook.CookId);
        Assert.StartsWith($"cooks/{cook.CookId}/photo/", key);
        var stored = fixture.Factory.Images.Objects[key!];
        using (var codec = SkiaSharp.SKCodec.Create(new MemoryStream(stored.Content)))
        {
            Assert.Equal(SkiaSharp.SKEncodedImageFormat.Webp, codec.EncodedFormat);
            Assert.Equal((800, 600), (codec.Info.Width, codec.Info.Height));
        }

        var botPhoto = Assert.Single(Assert.Single(Api.CallsTo(botId, "setMyProfilePhoto")).FileContents);
        using var jpeg = SkiaSharp.SKCodec.Create(new MemoryStream(botPhoto));
        Assert.Equal((SkiaSharp.SKEncodedImageFormat.Jpeg, 800, 600), (jpeg.EncodedFormat, jpeg.Info.Width, jpeg.Info.Height));
    }

    /// <summary>SPEC acceptance: the photo is replaced in the panel, and the bot's photo follows.</summary>
    [Fact]
    public async Task PanelPhotoChange_ReplacesTheR2PhotoAndTheBotPhoto()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = CookClient(cook);
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Preppa.Api.Tests.Cooks.CookApi.Jpeg(1000, 1000)), "file", "me.jpg" } };

        using var response = await client.PutAsync("/api/cook/photo", form, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var key = await PhotoKeyAsync(cook.CookId);
        Assert.True(fixture.Factory.Images.Objects.ContainsKey(key!));
        var call = await Api.WaitForAsync(call => call.BotId == cook.BotId && call.Method == "setMyProfilePhoto", TimeSpan.FromSeconds(30));
        using var jpeg = SkiaSharp.SKCodec.Create(new MemoryStream(Assert.Single(call.FileContents)));
        Assert.Equal((SkiaSharp.SKEncodedImageFormat.Jpeg, 800, 800), (jpeg.EncodedFormat, jpeg.Info.Width, jpeg.Info.Height));
        Assert.NotNull((await ManagedBotTests.WaitForBotAsync(fixture.Services, cook.BotId, row => row.ProfileSyncedAt != null)).ProfileSyncedAt);
    }

    [Fact]
    public async Task FailedPhoto_IsNotSwallowed_AndTheJobRetriesItUntilItIsSet()
    {
        // C4: a photo failure keeps the bot unsynced, records why, and is retried.
        var (_, botId) = await CreateBotAsync("photo_fail_bot", script: id =>
            Api.Enqueue(id, "setMyProfilePhoto", FakeTelegramResponse.Error(502, "Bad Gateway")));

        var failed = await WaitForStepAsync(botId, BotSetupStepKind.Photo, step => step.LastError != null);
        Assert.Null(failed.DoneAt);
        Assert.StartsWith("502", failed.LastError, StringComparison.Ordinal);
        Assert.Null((await ManagedBotTests.FindBotAsync(fixture.Services, botId))!.ProfileSyncedAt);

        var bot = await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        Assert.Equal(2, Api.CallsTo(botId, "setMyProfilePhoto").Count);
        Assert.NotNull((await StepsAsync(bot.Id)).Single(step => step.Kind == BotSetupStepKind.Photo).DoneAt);
    }

    [Fact]
    public async Task PhotoStep_WhenR2IsDown_StaysOpenAndIsRetriedNotSkipped()
    {
        // Task 5 (B1): a failing R2 is not "no photo": the step must not finish without setting the bot's photo.
        var prefix = "";
        var (_, botId) = await CreateBotAsync(
            "photo_r2_down_bot",
            beforeBot: cook =>
            {
                prefix = $"cooks/{cook.CookId}/photo/";
                fixture.Factory.Images.FailReadsUnder(prefix, new ImageStoreUnavailableException(new HttpRequestException()));
            });
        try
        {
            var failed = await WaitForStepAsync(botId, BotSetupStepKind.Photo, step => step.LastError != null);
            Assert.Null(failed.DoneAt);
            Assert.Empty(Api.CallsTo(botId, "setMyProfilePhoto"));
        }
        finally
        {
            fixture.Factory.Images.ClearReadFaults(prefix);
        }

        var bot = await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        Assert.Single(Api.CallsTo(botId, "setMyProfilePhoto"));
        Assert.NotNull((await StepsAsync(bot.Id)).Single(step => step.Kind == BotSetupStepKind.Photo).DoneAt);
    }

    [Fact]
    public async Task PhotoStep_WhenTheR2WriteFails_StaysOpenAndIsRetriedNotSkipped()
    {
        // Final review M2: a failing put (copying the registration photo to R2) is not "R2 not configured": the step must
        // not fall back to the Telegram file and finish; it stays open and is retried until the copy is stored.
        var prefix = "";
        var (cook, botId) = await CreateBotAsync(
            "photo_r2_put_down_bot",
            beforeBot: seeded =>
            {
                prefix = $"cooks/{seeded.CookId}/photo/";
                fixture.Factory.Images.FailWritesUnder(prefix, new ImageStoreUnavailableException(new HttpRequestException()));
            });
        try
        {
            var failed = await WaitForStepAsync(botId, BotSetupStepKind.Photo, step => step.LastError != null);
            Assert.Null(failed.DoneAt);
            Assert.Empty(Api.CallsTo(botId, "setMyProfilePhoto"));
            Assert.Null(await PhotoKeyAsync(cook.CookId));
        }
        finally
        {
            fixture.Factory.Images.ClearWriteFaults(prefix);
        }

        var bot = await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        Assert.Single(Api.CallsTo(botId, "setMyProfilePhoto"));
        Assert.StartsWith(prefix, await PhotoKeyAsync(cook.CookId), StringComparison.Ordinal);
        Assert.NotNull((await StepsAsync(bot.Id)).Single(step => step.Kind == BotSetupStepKind.Photo).DoneAt);
    }

    [Fact]
    public async Task AStepThatKeepsFailing_DoesNotHoldUpTheWebhookOrTheOtherSteps()
    {
        // C7: steps do not depend on each other; a refused name leaves everything else set up.
        var (_, botId) = await CreateBotAsync("independent_bot", script: id =>
            Api.On(id, "setMyName", _ => FakeTelegramResponse.Error(400, "Bad Request: name is invalid")));

        // The name comes second and keeps failing; the six steps after it are done all the same.
        await WaitForAsync(async () => await ManagedBotTests.FindBotAsync(fixture.Services, botId) is { } row
            && (await StepsAsync(row.Id)).Count(step => step.Kind != BotSetupStepKind.Name && step.DoneAt != null) == 7);

        var bot = (await ManagedBotTests.FindBotAsync(fixture.Services, botId))!;
        var name = (await StepsAsync(bot.Id)).Single(step => step.Kind == BotSetupStepKind.Name);
        Assert.True(name.Attempts >= 1);
        Assert.Null(name.DoneAt);
        Assert.StartsWith("400", name.LastError, StringComparison.Ordinal);
        Assert.Null(bot.ProfileSyncedAt);
        Assert.Single(Api.CallsTo(botId, "setWebhook"));
    }

    [Fact]
    public async Task TokenRefreshDuringSetUp_DoesNotWaitForIt_AndTheNewTokenWins()
    {
        // C6: the set-up's first call is on its way with the old token when the new one arrives. The refresh is done at
        // once, and the old token's 401 that comes after it must not mark the fresh bot revoked.
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        var botId = ManagedBotTests.NextBotId();
        var oldToken = ManagedBotTests.NewToken(botId);
        var newToken = ManagedBotTests.NewToken(botId);
        Api.SetManagedBotToken(botId, oldToken);
        var held = Api.Hold(botId, "setWebhook", call => call.Token == oldToken);
        try
        {
            await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "race_bot"));
            await Api.WaitForAsync(call => call.BotId == botId && call.Method == "setWebhook");

            Api.SetManagedBotToken(botId, newToken);
            Api.Revoke(oldToken);
            await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, "race_bot"))
                .WaitAsync(TimeSpan.FromSeconds(20), Ct);
        }
        finally
        {
            // Whatever happened: the one set-up worker of the shared host waits for this answer.
            held.SetResult(FakeTelegramResponse.Error(401, "Unauthorized"));
        }

        var bot = await ManagedBotTests.WaitForBotAsync(
            fixture.Services, botId, row => row.Status == CookBotStatus.Active && row.ProfileSyncedAt != null);
        Assert.Equal(newToken, ManagedBotTests.Unprotect(fixture.Services, bot));
        Assert.Equal(newToken, Api.CallsTo(botId, "setWebhook")[^1].Token);
    }

    [Fact]
    public async Task CookBotRow_HasAConcurrencyToken()
    {
        // C6: xmin catches a save over a row another writer changed in between.
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await using var first = fixture.Services.CreateAsyncScope();
        await using var second = fixture.Services.CreateAsyncScope();
        var stale = await first.ServiceProvider.GetRequiredService<PreppaDbContext>().CookBots.IgnoreQueryFilters()
            .SingleAsync(bot => bot.BotId == cook.BotId, Ct);
        var fresh = await second.ServiceProvider.GetRequiredService<PreppaDbContext>().CookBots.IgnoreQueryFilters()
            .SingleAsync(bot => bot.BotId == cook.BotId, Ct);

        fresh.Username = "changed_bot";
        await second.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
        stale.Status = CookBotStatus.TokenRevoked;

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => first.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData("name", 65)]
    [InlineData("description", 513)]
    [InlineData("shortDescription", 121)]
    public async Task BotProfileEndpoint_RejectsTextOverTelegramsLimit(string field, int length)
    {
        // C7: lengths are checked when the cook enters them, not when Telegram refuses them.
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = CookClient(cook);

        using var response = await client.PatchAsJsonAsync(
            "/api/cook/bot-profile", new Dictionary<string, string> { [field] = new string('a', length) }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// Step 18 (owner, 2026-12-08): the bot profile is set only for the default (Uzbek) and ru language codes, so an
    /// English description would never be shown: refused.
    /// </summary>
    [Fact]
    public async Task BotProfileEndpoint_RefusesEnglishTexts()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        using var client = CookClient(cook);

        using var response = await client.PatchAsJsonAsync(
            "/api/cook/bot-profile", new { description = "Home-cooked food", language = "en" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("language", body, StringComparison.Ordinal);
        await using var scope = fixture.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().MessageTemplates.IgnoreQueryFilters()
            .AnyAsync(row => row.CookId == cook.CookId && row.Lang == Domain.Users.Language.En, Ct));
    }

    /// <summary>
    /// A cook without a bot has no bot lock: the first text sent twice at once (a double tap) is one row, and the later
    /// one stays in it.
    /// </summary>
    [Fact]
    public async Task BotProfileEndpoint_FirstTextTwiceAtOnce_BeforeTheBot_BothSucceed()
    {
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        using var client = CookClient(new SeededCook(cook.CookId, cook.OwnerUserId, cook.OwnerTelegramId, BotId: 0, "", ""));
        await using var other = await HeldTransaction.BeginAsync(fixture.Services, db =>
        {
            db.MessageTemplates.Add(new MessageTemplate { Key = "bot.description", Lang = Language.Uz, Text = "Birinchi", CookId = cook.CookId });
            return Task.CompletedTask;
        });

        var save = client.PatchAsJsonAsync("/api/cook/bot-profile", new { description = "Ikkinchi", shortDescription = "Qisqa" }, Ct);
        await other.WaitUntilBlockingAsync(save);
        await other.CommitAsync();
        using var response = await save;

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var texts = await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().MessageTemplates.IgnoreQueryFilters()
            .Where(row => row.CookId == cook.CookId).OrderBy(row => row.Key).Select(row => new { row.Key, row.Lang, row.Text }).ToListAsync(Ct);
        Assert.Equal(
            [("bot.description", Language.Uz, "Ikkinchi"), ("bot.short_description", Language.Uz, "Qisqa")],
            texts.Select(row => (row.Key, row.Lang, row.Text)));
    }

    [Fact]
    public async Task BotProfileEndpoint_AppliesTheChangeToTheBot()
    {
        // SPEC step 6: a change in the panel reaches the bot through the same set-up steps.
        var (cook, botId) = await CreateBotAsync("profile_edit_bot");
        var bot = await ManagedBotTests.WaitForBotAsync(fixture.Services, botId, row => row.ProfileSyncedAt != null);
        using var client = CookClient(new SeededCook(cook.CookId, cook.OwnerUserId, cook.OwnerTelegramId, botId, "", bot.WebhookSecret));

        using var response = await client.PatchAsJsonAsync(
            "/api/cook/bot-profile",
            new { name = new string('N', 64), shortDescription = "Eng mazali osh", description = "Uy ovqatlari, har kuni yangi menyu." },
            Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await Api.WaitForAsync(call => call.BotId == botId && call.Method == "setMyName" && call.Field("name") == new string('N', 64));
        await Api.WaitForAsync(call => call.BotId == botId && call.Method == "setMyShortDescription" && call.Field("short_description") == "Eng mazali osh");
        await Api.WaitForAsync(call => call.BotId == botId && call.Method == "setMyDescription" && call.Field("description") == "Uy ovqatlari, har kuni yangi menyu.");
    }

    /// <summary>A registered cook whose bot was just created; <paramref name="script"/> runs before the update.</summary>
    private async Task<(RegisteredCook Cook, long BotId)> CreateBotAsync(
        string username, Action<long>? script = null, Action<RegisteredCook>? beforeBot = null)
    {
        var cook = await PlatformBotTests.RegisterCookAsync(fixture.Factory, User(ApiSeed.NextTelegramId()));
        beforeBot?.Invoke(cook);
        var botId = ManagedBotTests.NextBotId();
        Api.SetManagedBotToken(botId, ManagedBotTests.NewToken(botId));
        script?.Invoke(botId);
        await ManagedBotTests.DeliverToPlatformAsync(fixture.Factory, ManagedBot(cook.OwnerTelegramId, botId, username));
        return (cook, botId);
    }

    private HttpClient CookClient(SeededCook cook) => fixture.CreateClient(fixture.Services.GetRequiredService<JwtIssuer>()
        .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token);

    private async Task<string?> PhotoKeyAsync(long cookId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Cooks.IgnoreQueryFilters()
            .Where(row => row.Id == cookId).Select(row => row.PhotoKey).SingleAsync(Ct);
    }

    private async Task<List<CookBotSetupStep>> StepsAsync(long cookBotId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookBotSetupSteps.IgnoreQueryFilters()
            .AsNoTracking().Where(step => step.CookBotId == cookBotId).ToListAsync(Ct);
    }

    private async Task<CookBotSetupStep> WaitForStepAsync(long botId, BotSetupStepKind kind, Func<CookBotSetupStep, bool> condition)
    {
        CookBotSetupStep? found = null;
        await WaitForAsync(async () =>
        {
            if (await ManagedBotTests.FindBotAsync(fixture.Services, botId) is not { } bot)
            {
                return false;
            }

            found = (await StepsAsync(bot.Id)).SingleOrDefault(step => step.Kind == kind);
            return found is not null && condition(found);
        });
        return found!;
    }

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The expected set-up state was not reached.");
            }

            await Task.Delay(100, Ct);
        }
    }
}
