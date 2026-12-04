using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// The customer's first entry (SPEC "Mijoz Mini App'i" 2, "Mijoz profillari"): the phone is verified through this
/// cook's bot before the profile is created; offices come only from the group the Mini App was opened from;
/// <c>requestWriteAccess</c> lets the bot message the customer.
/// </summary>
public sealed class CustomerOnboardingTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task NewCustomer_PhoneThenProfileThenGroupOfficeThenWriteAccess_ThenOrders()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(world, telegramId, firstName: "Dilnoza");
        using var client = fixture.CreateClient(session.Token);

        var fresh = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        using var tooEarly = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        Assert.Equal(("Dilnoza", false, null, false), (fresh.User.FirstName, fresh.PhoneVerified, fresh.Profile, fresh.IsPreview));
        await CustomerApi.AssertProblemAsync(tooEarly, HttpStatusCode.Conflict, "phone_not_verified");
        Assert.Equal(0, await ProfilesAsync(world, session.UserId));

        var phone = ApiSeed.NextPhone();
        await VerifyPhoneAsync(world, client, telegramId, phone.TrimStart('+'));
        var verified = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        Assert.Equal((true, phone), (verified.PhoneVerified, verified.User.Phone));

        using var created = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var profile = await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, created);
        Assert.Null(profile.Office);
        using var orderWithoutOffice = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        await CustomerApi.AssertProblemAsync(orderWithoutOffice, HttpStatusCode.Conflict, "office_required");

        var offices = await CustomerApi.GetAsync<List<CustomerOfficeResponse>>(Services, client, $"/api/customer/offices?group={world.GroupRef}");
        Assert.Equal([new CustomerOfficeResponse(world.OfficeId, "IT Park", "Mirzo Ulug'bek 1", "3-qavat", 5_000)], offices);

        using var patched = await client.PatchAsJsonAsync("/api/customer/profile", new { officeId = world.OfficeId, group = world.GroupRef }, Ct);
        var withOffice = await CustomerApi.ReadAsync<CustomerMeResponse>(Services, patched);
        Assert.Equal(world.OfficeId, withOffice.Profile!.Office!.Id);

        using var writeAccess = await client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, writeAccess.StatusCode);
        Assert.True((await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me")).Profile!.CanMessage);

        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        Assert.Equal(1, await ProfilesAsync(world, session.UserId));
    }

    /// <summary>
    /// SPEC acceptance (step 6): in a new customer's onboarding the phone is verified before the profile at this cook is
    /// created, so a person the cook added by phone keeps their orders and balance in that one profile on first open.
    /// </summary>
    [Fact]
    public async Task PhoneCustomer_FirstOpen_KeepsOrdersAndBalanceInTheSameProfile_NoSecondProfile()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(Services, world.Cook.CookId, phone: ApiSeed.NextPhone(), withOrder: true);
        await LedgerAsync(world.Cook.CookId, phoneCustomer.CookCustomerId, -35_000);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(world, telegramId);
        using var client = fixture.CreateClient(session.Token);

        using var beforeVerification = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        await CustomerApi.AssertProblemAsync(beforeVerification, HttpStatusCode.Conflict, "phone_not_verified");
        Assert.Equal(0, await ProfilesAsync(world, session.UserId));

        await VerifyPhoneAsync(world, client, telegramId, phoneCustomer.Phone.TrimStart('+'));
        using var profileResponse = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);

        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode); // the merged phone profile, not a new one
        var profile = await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, profileResponse);
        Assert.Equal(phoneCustomer.CookCustomerId, profile.Id);
        Assert.Equal(1, await ProfilesAsync(world, session.UserId));

        var history = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, client, "/api/customer/orders");
        Assert.Equal([phoneCustomer.OrderId!.Value], history.Orders.Select(order => order.Id));
        var balance = await CustomerApi.GetAsync<CustomerBalanceResponse>(Services, client, "/api/customer/balance");
        Assert.Equal((35_000L, -35_000L), (balance.Debt, balance.LedgerBalance));
    }

    /// <summary>
    /// Decision 3: the phone is verified again at every cook, through that cook's bot. A profile the second cook added
    /// by phone stays theirs (not merged, not visible) until the person verifies there too.
    /// </summary>
    [Fact]
    public async Task PhoneVerifiedAtAnotherCook_MustBeVerifiedAgainHere()
    {
        var first = await CustomerApi.SeedWorldAsync(Services);
        var second = await CustomerApi.SeedWorldAsync(Services);
        var phone = ApiSeed.NextPhone();
        var addedBySecond = await ApiSeed.SeedPhoneCustomerAsync(Services, second.Cook.CookId, phone, withOrder: true);
        var telegramId = ApiSeed.NextTelegramId();
        var atFirst = await LoginAsync(first, telegramId);
        using var firstClient = fixture.CreateClient(atFirst.Token);
        await VerifyPhoneAsync(first, firstClient, telegramId, phone.TrimStart('+'));

        var atSecond = await LoginAsync(second, telegramId);
        using var secondClient = fixture.CreateClient(atSecond.Token);
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, secondClient, "/api/customer/me");
        using var profile = await secondClient.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        var history = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, secondClient, "/api/customer/orders");

        Assert.Equal((false, null, null), (me.PhoneVerified, me.User.Phone, me.Profile));
        await CustomerApi.AssertProblemAsync(profile, HttpStatusCode.Conflict, "phone_not_verified");
        Assert.Empty(history.Orders);
        Assert.Equal(0, await ProfilesAsync(second, atSecond.UserId));

        // Verified through the second cook's bot: now that cook's phone profile becomes theirs.
        await VerifyPhoneAsync(second, secondClient, telegramId, phone.TrimStart('+'));
        using var merged = await secondClient.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        Assert.Equal(addedBySecond.CookCustomerId, (await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, merged)).Id);
        Assert.Equal(
            [addedBySecond.OrderId!.Value],
            (await CustomerApi.GetAsync<CustomerOrdersPage>(Services, secondClient, "/api/customer/orders")).Orders.Select(order => order.Id));
    }

    /// <summary>Change 1: only the offices of the group the customer came from; never another group's, never contacts.</summary>
    [Fact]
    public async Task Offices_OnlyThoseOfTheSignedGroup_WithoutContactPerson()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, withOffice: false);
        using var client = fixture.CreateClient(customer.Token);
        var forged = $"{world.OtherGroupId}_{world.GroupRef.Split('_')[1]}"; // another group's id with this group's signature

        using var groupResponse = await client.GetAsync($"/api/customer/offices?group={world.GroupRef}", Ct);
        var groupJson = await groupResponse.Content.ReadAsStringAsync(Ct);
        var otherGroup = await CustomerApi.GetAsync<List<CustomerOfficeResponse>>(Services, client, $"/api/customer/offices?group={world.OtherGroupRef}");
        var forgedList = await CustomerApi.GetAsync<List<CustomerOfficeResponse>>(Services, client, $"/api/customer/offices?group={forged}");
        var bareId = await CustomerApi.GetAsync<List<CustomerOfficeResponse>>(Services, client, $"/api/customer/offices?group={world.GroupId}");
        var none = await CustomerApi.GetAsync<List<CustomerOfficeResponse>>(Services, client, "/api/customer/offices");

        Assert.Contains("IT Park", groupJson);
        Assert.DoesNotContain("Bank Markaziy", groupJson);
        Assert.DoesNotContain("Yopilgan ofis", groupJson); // inactive
        Assert.DoesNotContain(CustomerApi.OfficeContactName, groupJson);
        Assert.DoesNotContain(CustomerApi.OfficeContactPhone, groupJson);
        Assert.Equal([world.OtherGroupOfficeId], otherGroup.Select(office => office.Id));
        Assert.Empty(forgedList);
        Assert.Empty(bareId);
        Assert.Empty(none);
    }

    /// <summary>Changing the office in the profile follows the same rule.</summary>
    [Fact]
    public async Task ProfileOffice_MustBelongToTheSignedGroup()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var otherGroupsOffice = await client.PatchAsJsonAsync("/api/customer/profile", new { officeId = world.OtherGroupOfficeId, group = world.GroupRef }, Ct);
        using var withoutGroup = await client.PatchAsJsonAsync("/api/customer/profile", new { officeId = world.OtherGroupOfficeId }, Ct);
        using var inactive = await client.PatchAsJsonAsync("/api/customer/profile", new { officeId = world.InactiveOfficeId, group = world.GroupRef }, Ct);
        using var fromItsGroup = await client.PatchAsJsonAsync("/api/customer/profile", new { officeId = world.OtherGroupOfficeId, group = world.OtherGroupRef }, Ct);

        await CustomerApi.AssertProblemAsync(otherGroupsOffice, HttpStatusCode.BadRequest, "office_not_in_group");
        await CustomerApi.AssertProblemAsync(withoutGroup, HttpStatusCode.BadRequest, "office_not_in_group");
        await CustomerApi.AssertProblemAsync(inactive, HttpStatusCode.BadRequest, "office_not_in_group");
        Assert.Equal(world.OtherGroupOfficeId, (await CustomerApi.ReadAsync<CustomerMeResponse>(Services, fromItsGroup)).Profile!.Office!.Id);
    }

    [Fact]
    public async Task Profile_NameLanguageAndReminders_Change()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await client.PatchAsJsonAsync("/api/customer/profile", new { firstName = "  Dilnoza opa ", language = "ru", remindersEnabled = true }, Ct);
        using var empty = await client.PatchAsJsonAsync("/api/customer/profile", new { firstName = " " }, Ct);

        var me = await CustomerApi.ReadAsync<CustomerMeResponse>(Services, response);
        Assert.Equal(("Dilnoza opa", Language.Ru, true), (me.User.FirstName, me.User.Language, me.Profile!.RemindersEnabled));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task NoOfficeRequest_TellsTheCookThroughThePlatformBot_AndIsRateLimited()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, withOffice: false, firstName: "Jasur");
        using var client = fixture.CreateClient(customer.Token);
        var phone = await PhoneAsync(customer.UserId);

        using var first = await client.PostAsJsonAsync("/api/customer/office-request", new { comment = "Yangi ofis, Chilonzor", group = world.GroupRef }, Ct);
        using var second = await client.PostAsJsonAsync("/api/customer/office-request", new { }, Ct);
        using var third = await client.PostAsJsonAsync("/api/customer/office-request", new { }, Ct);
        using var fourth = await client.PostAsJsonAsync("/api/customer/office-request", new { }, Ct);

        Assert.Equal(
            [HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests],
            new[] { first.StatusCode, second.StatusCode, third.StatusCode, fourth.StatusCode });
        var messages = await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), world.Cook.OwnerTelegramId);
        Assert.Equal(3, messages.Count);
        Assert.Equal(
            $"Mijoz o'z ofisini ro'yxatdan topmadi: Jasur, {phone}. Guruh: IT ofis guruhi. Izoh: Yangi ofis, Chilonzor. Ofisni qo'shing va guruhga biriktiring.",
            messages[0].Field("text"));
    }

    [Fact]
    public async Task WriteAccessAllowed_And_PrivateMessage_LetTheBotMessage_A403ClearsIt()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, canMessage: false);
        using var webhook = fixture.CreateClient();
        var from = TelegramUpdates.User(customer.TelegramId);

        using var granted = await TelegramUpdates.PostAsync(webhook, world.Cook.BotId, world.Cook.WebhookSecret, TelegramUpdates.WriteAccessAllowed(from), Ct);
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        Assert.True(await CanMessageAsync(customer.ProfileId!.Value));

        // The customer blocks the bot: the next private message is refused with 403.
        fixture.Factory.Telegram.Enqueue(
            world.Cook.BotId, "sendMessage", call => call.Field("chat_id") == customer.TelegramId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));
        using var client = fixture.CreateClient(customer.Token);
        using var order = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        await Outbox.DrainedAsync(Services, customer.TelegramId);
        Assert.False(await CanMessageAsync(customer.ProfileId!.Value));

        // Writing to the bot (/start) opens the chat again.
        using var start = await TelegramUpdates.PostAsync(webhook, world.Cook.BotId, world.Cook.WebhookSecret, TelegramUpdates.Text(from, "/start"), Ct);
        Assert.True(await CanMessageAsync(customer.ProfileId!.Value));
    }

    /// <summary>The two-click path: the group post's <c>start=m_&lt;menu&gt;_g_&lt;ref&gt;</c> reaches the Mini App button.</summary>
    [Fact]
    public async Task StartWithMenuAndGroup_MiniAppButtonCarriesTheSignedGroup_AForgedOneIsDropped()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        using var webhook = fixture.CreateClient();
        var telegramId = ApiSeed.NextTelegramId();
        var from = TelegramUpdates.User(telegramId);
        var forged = $"{world.OtherGroupId}_{world.GroupRef.Split('_')[1]}";

        using var valid = await TelegramUpdates.PostAsync(
            webhook, world.Cook.BotId, world.Cook.WebhookSecret, TelegramUpdates.Text(from, $"/start m_{world.MenuId}_g_{world.GroupRef}"), Ct);
        using var tampered = await TelegramUpdates.PostAsync(
            webhook, world.Cook.BotId, world.Cook.WebhookSecret, TelegramUpdates.Text(from, $"/start m_{world.MenuId}_g_{forged}"), Ct);

        var replies = await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, telegramId);
        Assert.Equal(2, replies.Count);
        string Url(TelegramCall call) => call.Json("reply_markup")!["inline_keyboard"]![0]![0]!["web_app"]!["url"]!.GetValue<string>();
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={world.Cook.BotId}&m={world.MenuId}&g={world.GroupRef}", Url(replies[0]));
        Assert.Equal($"{ApiFactory.MiniAppUrl}?b={world.Cook.BotId}&m={world.MenuId}", Url(replies[1]));
    }

    // ---- helpers ----

    private async Task<MiniAppLoginResponse> LoginAsync(CustomerWorld world, long telegramId, string firstName = "Test")
    {
        using var anonymous = fixture.CreateClient();
        using var login = await anonymous.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = world.Cook.BotId, initData = MiniAppLoginTests.SignedInitData(world.Cook.BotToken, telegramId, firstName: firstName) },
            Ct);
        return await CustomerApi.ReadAsync<MiniAppLoginResponse>(Services, login);
    }

    /// <summary>The Mini App opens the pending request, then Telegram delivers the user's own contact to the bot's webhook.</summary>
    private async Task VerifyPhoneAsync(CustomerWorld world, HttpClient client, long telegramId, string phone)
    {
        using var pending = await client.PostAsync("/api/customer/phone", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        using var webhook = fixture.CreateClient();
        using var contact = await TelegramUpdates.PostAsync(
            webhook, world.Cook.BotId, world.Cook.WebhookSecret,
            TelegramUpdates.Contact(TelegramUpdates.User(telegramId), telegramId, phone), Ct);
        Assert.Equal(HttpStatusCode.OK, contact.StatusCode);
    }

    private async Task<int> ProfilesAsync(CustomerWorld world, long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookCustomers.IgnoreQueryFilters()
            .CountAsync(profile => profile.CookId == world.Cook.CookId && profile.UserId == userId, Ct);
    }

    private async Task<bool> CanMessageAsync(long profileId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().CookCustomers.IgnoreQueryFilters()
            .Where(profile => profile.Id == profileId).Select(profile => profile.CanMessage).SingleAsync(Ct);
    }

    private async Task<string?> PhoneAsync(long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.Id == userId).Select(user => user.Phone).SingleAsync(Ct);
    }

    private async Task LedgerAsync(long cookId, long profileId, long amount)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        db.LedgerEntries.Add(new LedgerEntry { CookId = cookId, CookCustomerId = profileId, Type = LedgerEntryType.Adjustment, Amount = amount });
        await db.SaveChangesAsync(Ct);
    }
}
