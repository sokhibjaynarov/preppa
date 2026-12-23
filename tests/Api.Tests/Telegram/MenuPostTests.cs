using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.MenuPosts;
using Preppa.Api.Tests.Cooks;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests.Telegram;

/// <summary>
/// Menu posts in groups (SPEC "Menyu posti"): the shared host runs MenuPostPublisher and MenuPostUpdater against the
/// fake Bot API. Each test has its own cook, bot and group chat, so calls are matched by bot and chat.
/// </summary>
public sealed class MenuPostTests(ApiPostgresFixture fixture)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => CookApi.Ct;

    private FakeTelegramApi Telegram => fixture.Factory.Telegram;

    [Fact]
    public async Task PublishNow_PostsDishPhotoFromCooksBot_WithMenuTextAndMainMiniAppButton()
    {
        using var api = await CookApi.CreateAsync(fixture);
        await SetMainMiniAppAsync(api, true);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));

        var post = await PostCallAsync(api, group, "sendPhoto");

        Assert.Equal(api.Cook.BotId, post.BotId); // the cook's own bot: its name and photo
        var caption = post.Field("caption")!;
        Assert.Contains("Plov — 30 000 so'm (qoldi 5)", caption);
        Assert.Contains($"Buyurtma: {TashkentTime.TimeOfDay(menu.DeadlineAt):HH\\:mm} gacha", caption);
        Assert.Contains("Yetkazish: 12:30–13:30", caption);
        Assert.Equal($"https://t.me/cook_{api.Cook.BotId}_bot?startapp=m_{menu.Id}_g_{GroupRef(group)}", ButtonUrl(post));
        Assert.Single(post.FileContents);
        Assert.Equal([0xFF, 0xD8], post.FileContents[0][..2]); // JPEG for Telegram, converted from the stored WebP
        var row = await WaitForRowAsync(menu.Id, group.Id, saved => saved.Status == MenuPostStatus.Posted);
        Assert.Equal((MenuPostStatus.Posted, true, caption), (row.Status, row.HasPhoto, row.LastText));
        Assert.NotNull(row.MessageId);
    }

    /// <summary>A group added to an open menu gets the same post at once; the first group's post is not sent again.</summary>
    [Fact]
    public async Task MoreGroups_OfAnOpenMenu_GetItsPost_TheOthersNothingNew()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var (first, second) = (await GroupAsync(api), await GroupAsync(api));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [first.Id], (plov.Id, 30_000, 5));
        await WaitForRowAsync(menu.Id, first.Id, row => row.Status == MenuPostStatus.Posted);

        await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/groups", new { groupIds = new[] { first.Id, second.Id } });

        var post = await PostCallAsync(api, second, "sendMessage");
        Assert.Contains("Plov — 30 000 so'm (qoldi 5)", post.Field("text"));
        Assert.EndsWith($"m_{menu.Id}_g_{GroupRef(second)}", ButtonUrl(post), StringComparison.Ordinal);
        await WaitForRowAsync(menu.Id, second.Id, row => row.Status == MenuPostStatus.Posted);
        Assert.Equal(1, Telegram.Calls.Count(call => call.BotId == api.Cook.BotId && call.Method == "sendMessage" && call.Field("chat_id") == Chat(first)));
    }

    /// <summary>One photo per post: two photographed dishes used to show only the first. Now one sendPhoto carries a collage of both.</summary>
    [Fact]
    public async Task TwoPhotographedDishes_PostOneCollagePhoto()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var manti = await DishWithPhotoAsync(api, "Manti", 25_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null), (manti.Id, 25_000, null));

        var post = await PostCallAsync(api, group, "sendPhoto");

        var caption = post.Field("caption")!;
        Assert.Contains("Plov", caption);
        Assert.Contains("Manti", caption);
        var photo = Assert.Single(post.FileContents);
        using var collage = SkiaSharp.SKBitmap.Decode(photo);
        Assert.Equal((PhotoCollage.Width, PhotoCollage.HeightFor(2)), (collage.Width, collage.Height));
        Assert.Equal(1, Telegram.Calls.Count(call => call.BotId == api.Cook.BotId && call.Method == "sendPhoto" && call.Field("chat_id") == Chat(group))); // one message, not one per dish
        Assert.True((await WaitForRowAsync(menu.Id, group.Id, row => row.Status == MenuPostStatus.Posted)).HasPhoto);
    }

    [Fact]
    public async Task OnePhotographedDish_AmongSeveral_PostsThatPhotoAlone()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var salad = await MenuEndpointsTests.DishAsync(api, "Salat", 12_000);
        await PublishAsync(api, [group.Id], (salad.Id, 12_000, null), (plov.Id, 30_000, null));

        var post = await PostCallAsync(api, group, "sendPhoto");

        using var photo = SkiaSharp.SKBitmap.Decode(Assert.Single(post.FileContents));
        Assert.Equal((600, 400), (photo.Width, photo.Height)); // the dish photo itself, not a collage
    }

    /// <summary>A dish photo that is gone from R2 is left out; the other still goes out (alone), the menu is not held back.</summary>
    [Fact]
    public async Task OneOfTwoPhotosUnreadable_PostsTheOtherAlone()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var manti = await DishWithPhotoAsync(api, "Manti", 25_000);
        var key = DishEndpointsTests.KeyOf((await api.GetAsync<DishResponse>($"/api/cook/dishes/{plov.Id}")).PhotoUrl);
        fixture.Factory.Images.FailReads(key, new TimeoutException("R2 did not answer"));
        await PublishAsync(api, [group.Id], (plov.Id, 30_000, null), (manti.Id, 25_000, null));

        var post = await PostCallAsync(api, group, "sendPhoto");

        using var photo = SkiaSharp.SKBitmap.Decode(Assert.Single(post.FileContents));
        Assert.Equal((600, 400), (photo.Width, photo.Height));
    }

    /// <summary>The collage holds at most four photos; the caption still lists every dish.</summary>
    [Fact]
    public async Task SixPhotographedDishes_CollageOfFour()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var items = new List<(long, long, int?)>();
        for (var i = 0; i < 6; i++)
        {
            var dish = await DishWithPhotoAsync(api, $"Taom {i}", 10_000 + i);
            items.Add((dish.Id, 10_000 + i, null));
        }

        await PublishAsync(api, [group.Id], [.. items]);

        var post = await PostCallAsync(api, group, "sendPhoto");

        using var collage = SkiaSharp.SKBitmap.Decode(Assert.Single(post.FileContents));
        Assert.Equal((PhotoCollage.Width, PhotoCollage.HeightFor(4)), (collage.Width, collage.Height));
        Assert.Contains("Taom 5", post.Field("caption"));
    }

    [Fact]
    public async Task NoPhotos_PostsTextWithTwoClickLink()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        var post = await PostCallAsync(api, group, "sendMessage");

        Assert.Contains("Plov — 30 000 so'm", post.Field("text"));
        Assert.DoesNotContain("qoldi", post.Field("text"));
        Assert.Equal($"https://t.me/cook_{api.Cook.BotId}_bot?start=m_{menu.Id}_g_{GroupRef(group)}", ButtonUrl(post));
        Assert.False((await WaitForRowAsync(menu.Id, group.Id, row => row.Status == MenuPostStatus.Posted)).HasPhoto);
    }

    [Fact]
    public async Task NoDishPhoto_UsesCooksPhoto()
    {
        using var api = await CookApi.CreateAsync(fixture);
        using (var upload = await api.UploadAsync("/api/cook/photo", CookApi.Jpeg(400, 400)))
        {
            upload.EnsureSuccessStatusCode();
        }

        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        var post = await PostCallAsync(api, group, "sendPhoto");

        Assert.Contains("Plov", post.Field("caption"));
    }

    [Fact]
    public async Task CaptionOver1024_PostsTextInstead()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var items = new List<(long, long, int?)>();
        for (var i = 0; i < 12; i++)
        {
            var dish = await DishWithPhotoAsync(api, $"Juda uzun nomli taom {i} " + new string('a', 70), 30_000 + i);
            items.Add((dish.Id, 30_000 + i, null));
        }

        await PublishAsync(api, [group.Id], [.. items]);

        var post = await PostCallAsync(api, group, "sendMessage");
        Assert.InRange(post.Field("text")!.Length, 1025, 4096);
    }

    /// <summary>Review #3: a group that forbids media for members still gets the menu, as text.</summary>
    [Fact]
    public async Task PhotoRefusedByTheGroup_PostsTextInstead()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendPhoto", call => call.Field("chat_id") == Chat(group),
            FakeTelegramResponse.Error(400, "Bad Request: not enough rights to send photos to the chat"));
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        var text = await PostCallAsync(api, group, "sendMessage");

        Assert.Contains("Plov", text.Field("text"));
        var row = await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Posted);
        Assert.False(row.HasPhoto);
    }

    /// <summary>Review #7: a photo that cannot be read (R2 timeout) means a text post, not a stuck one.</summary>
    [Fact]
    public async Task PhotoReadTimesOut_PostsTextInstead()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var key = DishEndpointsTests.KeyOf((await api.GetAsync<DishResponse>($"/api/cook/dishes/{plov.Id}")).PhotoUrl);
        fixture.Factory.Images.FailReads(key, new TimeoutException("R2 did not answer"));
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        await PostCallAsync(api, group, "sendMessage");

        Assert.Equal(MenuPostStatus.Posted, (await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Posted)).Status);
    }

    /// <summary>Review #2: dishes added after publishing must not push a photo caption past Telegram's 1024.</summary>
    [Fact]
    public async Task CaptionGrowsAfterPublishing_EditStaysWithin1024()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await DishWithPhotoAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, group, "sendPhoto");

        for (var i = 0; i < 12; i++)
        {
            var dish = await MenuEndpointsTests.DishAsync(api, $"Juda uzun nomli taom {i} " + new string('a', 70), 20_000 + i);
            await api.PostAsync<MenuItemResponse>($"/api/cook/menus/{menu.Id}/items", new { dishId = dish.Id, price = 20_000 + i, portionLimit = (int?)null });
        }

        // The updater may edit in between, with only some of the dishes: once the text is cut ("…"), more dishes do not change it.
        var edit = await Telegram.WaitForAsync(
            call => call.BotId == api.Cook.BotId && call.Method == "editMessageCaption" && call.Field("chat_id") == Chat(group)
                && call.Field("caption")!.Contains("\n…", StringComparison.Ordinal),
            Wait);

        var caption = edit.Field("caption")!;
        Assert.InRange(caption.Length, 1, 1024);
        Assert.Contains("Juda uzun nomli taom 0", caption, StringComparison.Ordinal);
        Assert.StartsWith("🍽", caption);
        Assert.Contains("Plov — 30 000 so'm (qoldi 5)", caption);
        await WaitForRowAsync(menu.Id, group.Id, row => row.LastText == caption);
    }

    [Fact]
    public async Task GroupInRussian_PostsInRussian()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group.Id}", new { language = "ru", addressIds = Array.Empty<long>() });
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));

        var post = await PostCallAsync(api, group, "sendMessage");

        Assert.Contains("Plov — 30 000 сум (осталось 5)", post.Field("text"));
        Assert.Equal("Заказать", post.Json("reply_markup")!["inline_keyboard"]![0]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task TransientError_StaysPendingWithGrowingDelay()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendMessage", call => call.Field("chat_id") == Chat(group), FakeTelegramResponse.Error(502, "Bad Gateway"));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        var row = await WaitForRowAsync(menu.Id, group.Id, post => post.Attempts == 1);

        Assert.Equal(MenuPostStatus.Pending, row.Status);
        Assert.InRange(row.NextAttemptAt!.Value, DateTimeOffset.UtcNow.AddSeconds(15), DateTimeOffset.UtcNow.AddMinutes(2));
    }

    /// <summary>
    /// The menu is in the group, but its message id is lost with Telegram's answer: it counts as posted and stays as it is.
    /// The group never gets it twice.
    /// </summary>
    [Theory]
    [InlineData("sendMessage")]
    [InlineData("sendPhoto")]
    public async Task TakenButTheAnswerIsLost_IsPostedOnce_AndNotEdited(string method)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var lost = await GroupAsync(api);
        var other = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, method, call => call.Field("chat_id") == Chat(lost), FakeTelegramResponse.Ok(null).CutOff());
        var plov = method == "sendPhoto" ? await DishWithPhotoAsync(api, "Plov", 30_000) : await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [lost.Id, other.Id], (plov.Id, 30_000, 5));

        var row = await WaitForRowAsync(menu.Id, lost.Id, post => post.Status == MenuPostStatus.Posted || post.Attempts > 0);
        Assert.Equal(MenuPostStatus.Posted, row.Status);
        Assert.NotNull(row.EditsStoppedAt);
        // It is in the group: the cook's screen says so and names no failure.
        Assert.Null(Assert.Single((await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Posts, post => post.GroupId == lost.Id).Reason);

        await OrderAsync(api, menu, address.Id, "90 700 00 01"); // the text changes: the other group's post is edited
        await Telegram.WaitForAsync(
            call => call.BotId == api.Cook.BotId && call.Method.StartsWith("edit", StringComparison.Ordinal) && call.Field("chat_id") == Chat(other), Wait);
        await Task.Delay(fixture.UpdateInterval * 3, Ct);
        Assert.Equal(method, Assert.Single(Telegram.Calls, call => call.BotId == api.Cook.BotId && call.Field("chat_id") == Chat(lost)).Method);
    }

    [Fact]
    public async Task PermanentError_FailsAndTellsTheCook_RetrySendsAgain()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendMessage", call => call.Field("chat_id") == Chat(group), FakeTelegramResponse.Error(403, "Forbidden: bot was kicked from the supergroup chat"));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        var failed = await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Failed);
        Assert.NotNull(failed.Error);
        var alert = await WaitForCookAlertAsync(api, text => text.Contains(group.Title, StringComparison.Ordinal));
        Assert.Contains("bot guruhda yo'q yoki yozish taqiqlangan", alert);
        Assert.Contains("Qayta yuborish", alert);

        var retried = await api.PostAsync<MenuResponse>($"/api/cook/menus/{menu.Id}/posts/{group.Id}/retry", new { });
        Assert.Contains(retried.Posts, post => post.GroupId == group.Id && post.Status is MenuPostStatus.Pending or MenuPostStatus.Posted);
        Assert.Equal(MenuPostStatus.Posted, (await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Posted)).Status);
    }

    /// <summary>16-qaror: a 400 is told apart by its description; what the cook can fix is said plainly.</summary>
    [Theory]
    [InlineData("Bad Request: chat not found", "Telegram guruhni topmadi", MenuPostReason.NotFound)]
    [InlineData("Bad Request: have no rights to send a message", "bot guruhda yo'q yoki yozish taqiqlangan", MenuPostReason.Forbidden)]
    [InlineData("Bad Request: not enough rights to send text messages to the chat", "bot guruhda yo'q yoki yozish taqiqlangan", MenuPostReason.Forbidden)]
    [InlineData("Bad Request: group chat was upgraded to a supergroup chat", "supergroup", MenuPostReason.Upgraded)]
    public async Task Refusal400_TheCookCanFix_IsExplained(string description, string expected, MenuPostReason reason)
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendMessage", call => call.Field("chat_id") == Chat(group), FakeTelegramResponse.Error(400, description));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Failed);
        var alert = await WaitForCookAlertAsync(api, text => text.Contains(group.Title, StringComparison.Ordinal));

        Assert.Contains(expected, alert);
        Assert.DoesNotContain("texnik xato", alert);
        Assert.Equal(reason, Assert.Single((await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Posts).Reason);
    }

    /// <summary>The menu's screen says why in the cook's language; Telegram's English stays in the stored error.</summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData(PostFailures.DeadlinePassed, MenuPostReason.Deadline)]
    [InlineData(PostFailures.NotInGroup, MenuPostReason.Forbidden)]
    [InlineData(PostFailures.BotGone, MenuPostReason.Forbidden)]
    [InlineData(PostFailures.DeadToken, MenuPostReason.Technical)]
    [InlineData("401: Unauthorized", MenuPostReason.Technical)]
    [InlineData("403: Forbidden: bot was kicked from the supergroup chat", MenuPostReason.Forbidden)]
    [InlineData("404: Not Found", MenuPostReason.Technical)]
    [InlineData("429: Too Many Requests: retry after 20", MenuPostReason.NoAnswer)]
    [InlineData("502: Bad Gateway", MenuPostReason.NoAnswer)]
    [InlineData("no answer: timeout", MenuPostReason.NoAnswer)]
    public void ReasonOf_ReadsTheStoredError(string? error, MenuPostReason? reason) => Assert.Equal(reason, PostFailures.ReasonOf(error));

    [Fact]
    public void ReasonOf_ReadsWhatIsWrittenWhenTelegramDoesNotAnswer() =>
        Assert.Equal(MenuPostReason.NoAnswer, PostFailures.ReasonOf(PostFailures.Describe(new BotCallFailedException("sendMessage", null, "timeout"))));

    /// <summary>16-qaror: any other 400 is our bug: Sentry (an Error log) and the owners hear of it; the cook sees "technical".</summary>
    [Fact]
    public async Task Refusal400_OurOwnBug_GoesToSentryAndOwners_CookSeesTechnicalError()
    {
        var owner = await Seed.ApiSeed.SeedAdminAsync(fixture.Services, Domain.Users.AdminRole.Owner);
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendMessage", call => call.Field("chat_id") == Chat(group), FakeTelegramResponse.Error(400, "Bad Request: message text is empty"));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));

        await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Failed);
        var cookAlert = await WaitForCookAlertAsync(api, text => text.Contains(group.Title, StringComparison.Ordinal));
        var ownerAlert = await Telegram.WaitForAsync(
            call => call.Method == "sendMessage" && call.Field("chat_id") == owner.TelegramId.ToString(CultureInfo.InvariantCulture)
                && call.Field("text")!.Contains(group.Title, StringComparison.Ordinal),
            Wait);

        Assert.Contains("texnik xato, tekshiryapmiz", cookAlert);
        Assert.Contains("message text is empty", ownerAlert.Field("text"));
        Assert.Contains(fixture.Logs.Entries, entry => entry.StartsWith("[Error]", StringComparison.Ordinal)
            && entry.Contains($"menu {menu.Id}", StringComparison.Ordinal));
    }

    /// <summary>The updater leaves groups the bot is no longer in alone.</summary>
    [Fact]
    public async Task Updater_SkipsGroupsWithoutTheBot()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var group = await GroupAsync(api);
        var stillLinked = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id, stillLinked.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, group, "sendMessage");
        await PostCallAsync(api, stillLinked, "sendMessage");
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().TgGroups.IgnoreQueryFilters()
                .Where(row => row.Id == group.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.BotStatus, GroupBotStatus.Kicked)
                    .SetProperty(row => row.BotRemovedAt, DateTimeOffset.UtcNow), Ct);
        }

        await OrderAsync(api, menu, address.Id, "90 600 00 01");

        // Control: the group that still has the bot is edited; the one without it is not.
        await Telegram.WaitForAsync(call => call.BotId == api.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == Chat(stillLinked), Wait);
        await Task.Delay(fixture.UpdateInterval * 3, Ct);
        Assert.DoesNotContain(Telegram.CallsTo(api.Cook.BotId, "editMessageText"), call => call.Field("chat_id") == Chat(group));
    }

    /// <summary>After a permanent edit refusal (message deleted, no rights) the post is no longer edited.</summary>
    [Fact]
    public async Task Updater_PermanentEditError_StopsEditingThatPost()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, group, "sendMessage");
        Telegram.On(api.Cook.BotId, "editMessageText", _ => FakeTelegramResponse.Error(400, "Bad Request: message to edit not found"));

        await OrderAsync(api, menu, address.Id, "90 600 00 02");
        await Telegram.WaitForAsync(call => call.BotId == api.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == Chat(group), Wait);
        await OrderAsync(api, menu, address.Id, "90 600 00 03");
        await Task.Delay(fixture.UpdateInterval * 4, Ct);

        Assert.Single(Telegram.CallsTo(api.Cook.BotId, "editMessageText"), call => call.Field("chat_id") == Chat(group));
        Assert.NotNull((await PostRowAsync(menu.Id, group.Id)).EditsStoppedAt);
        Assert.Null(Assert.Single((await api.GetAsync<MenuResponse>($"/api/cook/menus/{menu.Id}")).Posts).Reason);
    }

    /// <summary>A bot whose token died is edited no more: it used to fail every 30 seconds for each of its posts.</summary>
    [Fact]
    public async Task Updater_DeadBot_StopsEditingEveryPostOfIt_AndTheBotIsMarked()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var first = await GroupAsync(api);
        var second = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [first.Id, second.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, first, "sendMessage");
        await PostCallAsync(api, second, "sendMessage");
        Telegram.Revoke(api.Cook.BotToken);

        await OrderAsync(api, menu, address.Id, "90 600 00 04");
        await WaitForBotStatusAsync(api, CookBotStatus.TokenRevoked);
        await Task.Delay(fixture.UpdateInterval * 4, Ct);

        // One refused edit, whatever the number of posts; both keep their old text for when the bot is back.
        Assert.Single(Telegram.CallsTo(api.Cook.BotId, "editMessageText"));
        Assert.Null((await PostRowAsync(menu.Id, first.Id)).EditsStoppedAt);
        Assert.Null((await PostRowAsync(menu.Id, second.Id)).EditsStoppedAt);
    }

    [Fact]
    public async Task DeadBot_PostFailsAtOnce_TheBotIsMarked_AndTheNextPostAsksTelegramNoMore()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        Telegram.Revoke(api.Cook.BotToken);

        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));
        var post = await WaitForRowAsync(menu.Id, group.Id, row => row.Status == MenuPostStatus.Failed);

        Assert.StartsWith("401", post.Error, StringComparison.Ordinal);
        await WaitForBotStatusAsync(api, CookBotStatus.TokenRevoked);
        var alert = await Telegram.WaitForAsync( // the cook's own bot is dead: the platform bot tells the cook
            call => call.BotId == TelegramUpdates.PlatformBotId(fixture.Services) && call.Method == "sendMessage"
                && call.Field("chat_id") == api.Cook.OwnerTelegramId.ToString(CultureInfo.InvariantCulture)
                && call.Field("text")!.Contains(group.Title, StringComparison.Ordinal),
            Wait);
        Assert.Contains("texnik xato, tekshiryapmiz", alert.Field("text"));

        var calls = Telegram.Calls.Count(call => call.BotId == api.Cook.BotId);
        var other = await GroupAsync(api);
        await RetargetAsync(menu.Id, other.Id);
        Assert.Contains("token", (await WaitForRowAsync(menu.Id, other.Id, row => row.Status == MenuPostStatus.Failed)).Error, StringComparison.Ordinal);
        Assert.Equal(calls, Telegram.Calls.Count(call => call.BotId == api.Cook.BotId));
    }

    /// <summary>One 401 while the stored token is good (an old cached one was used): the post waits for its next attempt.</summary>
    [Fact]
    public async Task RefusedOldToken_LeavesThePostPending_AndTheBotRunning()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        Telegram.Enqueue(api.Cook.BotId, "sendMessage", call => call.Field("chat_id") == Chat(group), FakeTelegramResponse.Error(401, "Unauthorized"));
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);

        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));
        var post = await WaitForRowAsync(menu.Id, group.Id, row => row.Attempts == 1);

        Assert.Equal(MenuPostStatus.Pending, post.Status);
        await WaitForBotStatusAsync(api, CookBotStatus.Active);
    }

    [Fact]
    public async Task Retry_OnlyForFailedPostsOfOpenMenus()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, null));
        await WaitForRowAsync(menu.Id, group.Id, post => post.Status == MenuPostStatus.Posted);

        using var posted = await api.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/posts/{group.Id}/retry", new { }, Ct);
        using var other = await CookApi.CreateAsync(fixture);
        using var foreign = await other.Client.PostAsJsonAsync($"/api/cook/menus/{menu.Id}/posts/{group.Id}/retry", new { }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, posted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task ScheduledMenu_OpensAndPostsWhenItsTimeComes()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBody(Tomorrow, (plov.Id, 30_000, null)));
        var publishAt = TashkentTime.At(Tomorrow, new TimeOnly(8, 0));
        var scheduled = await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = new[] { group.Id }, publishAt });
        Assert.Equal(MenuStatus.Scheduled, scheduled.Status);

        await SetPublishAtAsync(draft.Id, DateTimeOffset.UtcNow.AddSeconds(-1));

        await PostCallAsync(api, group, "sendMessage");
        Assert.Equal(MenuStatus.Open, (await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}")).Status);
    }

    [Fact]
    public async Task ScheduledMenu_DeadlinePassedBeforePublishing_IsNotOpenedAndCookIsTold()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBody(Tomorrow, (plov.Id, 30_000, null)));
        await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds = new[] { group.Id }, publishAt = TashkentTime.At(Tomorrow, new TimeOnly(8, 0)) });

        // The server was down: both the publish time and the deadline are in the past now.
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
            await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == draft.Id).ExecuteUpdateAsync(set => set
                .SetProperty(menu => menu.PublishAt, DateTimeOffset.UtcNow.AddHours(-3))
                .SetProperty(menu => menu.DeadlineAt, DateTimeOffset.UtcNow.AddHours(-1)), Ct);
        }

        var alert = await WaitForCookAlertAsync(api, text => text.Contains("e'lon qilinmadi", StringComparison.Ordinal));

        var menu = await api.GetAsync<MenuResponse>($"/api/cook/menus/{draft.Id}");
        Assert.Equal(MenuStatus.Draft, menu.Status);
        Assert.Empty(menu.Posts);
        Assert.DoesNotContain(Telegram.CallsTo(api.Cook.BotId, "sendMessage"), call => call.Field("chat_id") == Chat(group));
        Assert.Contains("qoralamaga qaytdi", alert);
    }

    /// <summary>SPEC acceptance (step 5 part): after an order the post updates within 30 seconds.</summary>
    [Fact]
    public async Task OrderByCook_UpdatesThePostWithin30Seconds_AndOnlyWhenTextChanges()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), new MenuPostOptions().UpdateInterval);
        using var api = await CookApi.CreateAsync(fixture);
        var address = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var group = await GroupAsync(api);
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, group, "sendMessage");

        var watch = Stopwatch.StartNew();
        await OrderAsync(api, menu, address.Id, "90 500 00 01");
        var edit = await Telegram.WaitForAsync(
            call => call.BotId == api.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == Chat(group), Wait);
        watch.Stop();

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        Assert.Contains("Plov — 30 000 so'm (qoldi 4)", edit.Field("text"));
        await WaitForRowAsync(menu.Id, group.Id, row => row.LastText == edit.Field("text"));

        await Task.Delay(fixture.UpdateInterval * 3, Ct);
        Assert.Single(Telegram.CallsTo(api.Cook.BotId, "editMessageText"), call => call.Field("chat_id") == Chat(group));
    }

    /// <summary>SPEC acceptance (step 6 part): after a customer's own order in the Mini App, the group post updates within 30 seconds.</summary>
    [Fact]
    public async Task OrderByCustomer_UpdatesThePostWithin30Seconds()
    {
        using var api = await CookApi.CreateAsync(fixture);
        var itPark = await api.PostAsync<AddressResponse>("/api/cook/addresses", new { name = "IT Park", lat = 41.3111, lng = 69.2797 });
        var group = await GroupAsync(api);
        await api.PutAsync<CookGroupResponse>($"/api/cook/groups/{group.Id}", new { language = "uz", addressIds = new[] { itPark.Id } });
        var plov = await MenuEndpointsTests.DishAsync(api, "Plov", 30_000);
        var menu = await PublishAsync(api, [group.Id], (plov.Id, 30_000, 5));
        await PostCallAsync(api, group, "sendMessage");
        var token = await CustomerTokenAsync(api, itPark.Id);
        using var customer = fixture.CreateClient(token);

        var watch = Stopwatch.StartNew();
        using var order = await customer.PostAsJsonAsync($"/api/customer/menus/{menu.Id}/orders", new
        {
            clientRequestId = Guid.NewGuid(), items = new[] { new { menuItemId = menu.Items[0].Id, qty = 1 } }, paymentMethod = "cash",
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var edit = await Telegram.WaitForAsync(
            call => call.BotId == api.Cook.BotId && call.Method == "editMessageText" && call.Field("chat_id") == Chat(group)
                && call.Field("text")!.Contains("qoldi 4", StringComparison.Ordinal),
            Wait);
        watch.Stop();

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        Assert.Contains("Plov — 30 000 so'm (qoldi 4)", edit.Field("text"));
        Assert.DoesNotContain("IT Park", edit.Field("text"));
    }

    // ---- helpers ----

    private static DateOnly Tomorrow => TashkentTime.Today(DateTimeOffset.UtcNow).AddDays(1);

    private sealed record Group(long Id, long ChatId, string Title);

    /// <summary>The signed group ref the post's button carries, so the Mini App offers only this group's addresses.</summary>
    private string GroupRef(Group group) => fixture.Services.GetRequiredService<GroupRefs>().Create(group.Id);

    private static string Chat(Group group) => group.ChatId.ToString(CultureInfo.InvariantCulture);

    private static string ButtonUrl(TelegramCall call) =>
        call.Json("reply_markup")!["inline_keyboard"]![0]![0]!["url"]!.GetValue<string>();

    private async Task<Group> GroupAsync(CookApi api)
    {
        var id = await new MenuEndpointsTests(fixture).SeedGroupAsync(api);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var row = await db.TgGroups.IgnoreQueryFilters().SingleAsync(group => group.Id == id, Ct);
        var title = $"Ofis guruhi {id}";
        await db.TgGroups.IgnoreQueryFilters().Where(group => group.Id == id).ExecuteUpdateAsync(set => set.SetProperty(group => group.Title, title), Ct);
        return new Group(id, row.ChatId, title);
    }

    /// <summary>A Telegram customer of the cook with a profile at <paramref name="addressId"/>, and their Mini App token.</summary>
    private async Task<string> CustomerTokenAsync(CookApi api, long addressId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var telegramId = Seed.ApiSeed.NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = "Mijoz" };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        db.CookCustomers.Add(new CookCustomer { CookId = api.Cook.CookId, UserId = user.Id, DefaultAddressId = addressId });
        await db.SaveChangesAsync(Ct);
        return Customers.CustomerApi.Token(fixture.Services, api.Cook, user.Id, telegramId);
    }

    private async Task WaitForBotStatusAsync(CookApi api, CookBotStatus status)
    {
        var until = DateTime.UtcNow + Wait;
        while ((await ManagedBotTests.FindBotAsync(fixture.Services, api.Cook.BotId))!.Status != status)
        {
            Assert.True(DateTime.UtcNow < until, $"The bot did not become {status}.");
            await Task.Delay(50, Ct);
        }
    }

    private async Task SetMainMiniAppAsync(CookApi api, bool enabled)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookBots.IgnoreQueryFilters()
            .Where(bot => bot.CookId == api.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(bot => bot.HasMainWebApp, enabled), Ct);
    }

    private static async Task<DishResponse> DishWithPhotoAsync(CookApi api, string name, long price)
    {
        var dish = await MenuEndpointsTests.DishAsync(api, name, price);
        using var upload = await api.UploadAsync($"/api/cook/dishes/{dish.Id}/photo", CookApi.Jpeg(600, 400));
        upload.EnsureSuccessStatusCode();
        return dish;
    }

    private static async Task<MenuResponse> PublishAsync(CookApi api, long[] groupIds, params (long DishId, long Price, int? Limit)[] items)
    {
        var draft = await api.PostAsync<MenuResponse>("/api/cook/menus", MenuEndpointsTests.MenuBody(Tomorrow, items));
        return await api.PostAsync<MenuResponse>($"/api/cook/menus/{draft.Id}/publish", new { groupIds });
    }

    private static async Task OrderAsync(CookApi api, MenuResponse menu, long addressId, string phone)
    {
        var customer = await api.PostAsync<CookCustomerResponse>("/api/cook/customers", new { name = "Mijoz", phone, addressId });
        await api.PostAsync<PlacedOrderResponse>($"/api/cook/menus/{menu.Id}/orders", new
        {
            clientRequestId = Guid.NewGuid(), cookCustomerId = customer.Id, items = new[] { new { menuItemId = menu.Items[0].Id, qty = 1 } }, paymentMethod = "cash",
        });
    }

    /// <summary>Adds pending posts to an already open menu (as publishing would have), after its orders exist.</summary>
    private async Task RetargetAsync(long menuId, params long[] groupIds)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var cookId = await db.DailyMenus.IgnoreQueryFilters().Where(menu => menu.Id == menuId).Select(menu => menu.CookId).SingleAsync(Ct);
        db.MenuPosts.AddRange(groupIds.Select(groupId => new MenuPost { CookId = cookId, MenuId = menuId, GroupId = groupId }));
        await db.SaveChangesAsync(Ct);
        scope.ServiceProvider.GetRequiredService<MenuPostSignal>().Notify();
    }

    private async Task SetPublishAtAsync(long menuId, DateTimeOffset publishAt)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().DailyMenus.IgnoreQueryFilters()
            .Where(menu => menu.Id == menuId)
            .ExecuteUpdateAsync(set => set.SetProperty(menu => menu.PublishAt, publishAt), Ct);
        scope.ServiceProvider.GetRequiredService<MenuPostSignal>().Notify();
    }

    private Task<TelegramCall> PostCallAsync(CookApi api, Group group, string method) =>
        Telegram.WaitForAsync(call => call.BotId == api.Cook.BotId && call.Method == method && call.Field("chat_id") == Chat(group), Wait);

    private async Task<MenuPost> PostRowAsync(long menuId, long groupId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().MenuPosts.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(post => post.MenuId == menuId && post.GroupId == groupId, Ct);
    }

    /// <summary>For what is saved after Telegram answered: the call is seen here a moment before its row is.</summary>
    private async Task<MenuPost> WaitForRowAsync(long menuId, long groupId, Func<MenuPost, bool> done)
    {
        var deadline = DateTimeOffset.UtcNow + Wait;
        while (true)
        {
            var row = await PostRowAsync(menuId, groupId);
            if (done(row) || DateTimeOffset.UtcNow > deadline)
            {
                Assert.True(done(row), $"menu post is {row.Status}, attempts {row.Attempts}");
                return row;
            }

            await Task.Delay(200, Ct);
        }
    }

    private async Task<string> WaitForCookAlertAsync(CookApi api, Func<string, bool> match)
    {
        var call = await Telegram.WaitForAsync(
            call => call.BotId == api.Cook.BotId && call.Method == "sendMessage" // the cook's own bot (cook_chat_access)
                && call.Field("chat_id") == api.Cook.OwnerTelegramId.ToString(CultureInfo.InvariantCulture)
                && match(call.Field("text") ?? ""),
            Wait);
        return call.Field("text")!;
    }
}
