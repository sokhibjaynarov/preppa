using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Addresses;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Auth;
using Preppa.Api.Tests.Cooks;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Users;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// The customer's first entry (SPEC "Mijoz Mini App'i" 2, "Mijoz profillari"): the phone is verified through this
/// cook's bot before the profile is created; addresses come only from the group the Mini App was opened from;
/// <c>requestWriteAccess</c> lets the bot message the customer.
/// </summary>
public sealed class CustomerOnboardingTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CustomerApi.Ct;

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task NewCustomer_PhoneThenProfileThenGroupAddressThenWriteAccess_ThenOrders()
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
        Assert.Null(profile.Address);
        using var orderWithoutAddress = await CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBody(lines: [(world.PlovItemId, 1)]));
        await CustomerApi.AssertProblemAsync(orderWithoutAddress, HttpStatusCode.Conflict, "address_required");

        var addresses = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.GroupRef}");
        Assert.Equal(
            [new CustomerAddressResponse(
                world.AddressId, AddressKind.Shared, "IT Park", 41.3111, 69.2797, "Mirzo Ulug'bek 1", null, "3-qavat", null, null, null, IsDefault: false, DistanceKm: null)],
            addresses);

        using var patched = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = world.AddressId, group = world.GroupRef }, Ct);
        var withAddress = await CustomerApi.ReadAsync<CustomerMeResponse>(Services, patched);
        Assert.Equal(world.AddressId, withAddress.Profile!.Address!.Id);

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
        Assert.Equal(35_000L, balance.Debt);
    }

    /// <summary>
    /// The contact reached the bot before the cook added that phone by hand: the first entry takes the cook's profile over, so
    /// one phone is still one profile, with the order and the address the cook entered.
    /// </summary>
    [Fact]
    public async Task PhoneTheCookAddedAfterTheContact_IsTakenOverAtTheFirstEntry_WithItsOrderAndAddress()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient((await LoginAsync(world, telegramId)).Token);
        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));
        var phone = ApiSeed.NextPhone();
        await VerifyPhoneAsync(world, client, telegramId, phone.TrimStart('+')); // nothing to merge yet

        using var added = await cook.PostAsJsonAsync("/api/cook/customers", new { name = "Bahrom aka", phone }, Ct);
        var phoneCustomer = await CustomerApi.ReadAsync<CookCustomerResponse>(Services, added);
        using var saved = await cook.PostAsJsonAsync(
            $"/api/cook/customers/{phoneCustomer.Id}/addresses", new { name = "Uy", addressText = "Chilonzor 9" }, Ct);
        var address = await CustomerApi.ReadAsync<PersonalAddressResponse>(Services, saved);
        using var placed = await cook.PostAsJsonAsync(
            $"/api/cook/menus/{world.MenuId}/orders",
            new
            {
                clientRequestId = Guid.NewGuid(), cookCustomerId = phoneCustomer.Id,
                items = new[] { new { menuItemId = world.PlovItemId, qty = 1 } }, paymentMethod = "cash",
            },
            Ct);
        var order = (await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, placed)).Order;

        using var entered = await client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);

        Assert.Equal(HttpStatusCode.OK, entered.StatusCode); // the cook's profile, not a second one
        var profile = await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, entered);
        Assert.Equal((phoneCustomer.Id, address.Id), (profile.Id, profile.Address?.Id));
        Assert.Equal([phoneCustomer.Id], await ProfilesWithPhoneAsync(world, phone));
        var history = await CustomerApi.GetAsync<CustomerOrdersPage>(Services, client, "/api/customer/orders");
        Assert.Equal([order.Id], history.Orders.Select(row => row.Id));
    }

    /// <summary>The cook is adding the phone while the customer finishes the first entry: it waits, then takes that profile over.</summary>
    [Fact]
    public async Task PhoneTheCookIsAdding_FirstEntryWaits_AndTakesTheProfileOver()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient((await LoginAsync(world, telegramId)).Token);
        var phone = ApiSeed.NextPhone();
        await VerifyPhoneAsync(world, client, telegramId, phone.TrimStart('+'));
        var phoneCustomer = PhoneCustomer(world, phone);
        await using var adding = await HeldTransaction.BeginAsync(Services, async db =>
        {
            await PhoneCustomerLock.TakeAsync(db, world.Cook.CookId, phone, Ct);
            db.CookCustomers.Add(phoneCustomer);
        });

        var entering = client.PostAsJsonAsync("/api/customer/profile", new { }, Ct);
        await adding.WaitUntilBlockingAsync(entering);
        await adding.CommitAsync();

        using var entered = await entering;
        Assert.Equal(HttpStatusCode.OK, entered.StatusCode);
        Assert.Equal(phoneCustomer.Id, (await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, entered)).Id);
        Assert.Equal([phoneCustomer.Id], await ProfilesWithPhoneAsync(world, phone));
    }

    /// <summary>A double tap on the first entry: one new profile, and every answer names it.</summary>
    [Fact]
    public async Task FirstEntry_SentSeveralTimesAtOnce_CreatesOneProfile()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var telegramId = ApiSeed.NextTelegramId();
        using var client = fixture.CreateClient((await LoginAsync(world, telegramId)).Token);
        var phone = ApiSeed.NextPhone();
        await VerifyPhoneAsync(world, client, telegramId, phone.TrimStart('+'));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/customer/profile", new { }, Ct)));

        var created = Assert.Single(await ProfilesWithPhoneAsync(world, phone));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        foreach (var response in responses)
        {
            using (response)
            {
                Assert.Equal(created, (await CustomerApi.ReadAsync<CustomerProfileResponse>(Services, response)).Id);
            }
        }
    }

    /// <summary>The cook is adding the phone while the contact reaches the bot: the merge waits for that profile too.</summary>
    [Fact]
    public async Task PhoneTheCookIsAdding_TheContactWaits_AndMergesIt()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(world, telegramId);
        using var client = fixture.CreateClient(session.Token);
        var phone = ApiSeed.NextPhone();
        using var pending = await client.PostAsync("/api/customer/phone", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        var phoneCustomer = PhoneCustomer(world, phone);
        await using var adding = await HeldTransaction.BeginAsync(Services, async db =>
        {
            await PhoneCustomerLock.TakeAsync(db, world.Cook.CookId, phone, Ct);
            db.CookCustomers.Add(phoneCustomer);
        });

        using var webhook = fixture.CreateClient();
        var contact = TelegramUpdates.PostAsync(
            webhook, world.Cook.BotId, world.Cook.WebhookSecret,
            TelegramUpdates.Contact(TelegramUpdates.User(telegramId), telegramId, phone.TrimStart('+')), Ct);
        await adding.WaitUntilBlockingAsync(contact);
        await adding.CommitAsync();

        using var delivered = await contact;
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        Assert.Equal([phoneCustomer.Id], await ProfilesWithPhoneAsync(world, phone));
        Assert.Equal(1, await ProfilesAsync(world, session.UserId));
    }

    /// <summary>The other way round: the customer is finishing the first entry while the cook adds their phone.</summary>
    [Fact]
    public async Task FirstEntryInProgress_TheCooksAddWaits_AndNamesThatProfile()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, withProfile: false);
        var phone = (await PhoneAsync(customer.UserId))!;
        var own = new CookCustomer { CookId = world.Cook.CookId, UserId = customer.UserId };
        await using var entering = await HeldTransaction.BeginAsync(Services, async db =>
        {
            await PhoneCustomerLock.TakeAsync(db, world.Cook.CookId, phone, Ct);
            db.CookCustomers.Add(own);
        });

        using var cook = fixture.CreateClient(CustomerApi.CookToken(Services, world.Cook));
        var adding = cook.PostAsJsonAsync("/api/cook/customers", new { name = "Bahrom aka", phone }, Ct);
        await entering.WaitUntilBlockingAsync(adding);
        await entering.CommitAsync();

        using var refused = await adding;
        await CustomerApi.AssertProblemAsync(refused, HttpStatusCode.Conflict, "customer_exists");
        Assert.Equal(own.Id, await MenuEndpointsTests.ExistingIdAsync(refused, "existingCustomerId"));
        Assert.Equal([own.Id], await ProfilesWithPhoneAsync(world, phone));
    }

    /// <summary>
    /// Decision 3: the phone is verified again at every cook, through that cook's bot. A profile the second cook added
    /// by phone stays theirs (not merged, not visible) until the person verifies there too.
    /// </summary>
    [Fact]
    public async Task Me_NamesTheCooksBot_SoTheMapFallbackCanOpenItsChat()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var session = await LoginAsync(world, ApiSeed.NextTelegramId());
        using var client = fixture.CreateClient(session.Token);

        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");

        using var scope = Services.CreateScope();
        var username = await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookBots.IgnoreQueryFilters()
            .Where(bot => bot.CookId == world.Cook.CookId).Select(bot => bot.Username).SingleAsync(Ct);
        Assert.Equal(username, me.Cook.BotUsername);
    }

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

    /// <summary>Change 1: only the addresses of the group the customer came from; never another group's, never contacts.</summary>
    [Fact]
    public async Task Addresses_OnlyThoseOfTheSignedGroup_WithoutContactPerson()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);
        var forged = $"{world.OtherGroupId}_{world.GroupRef.Split('_')[1]}"; // another group's id with this group's signature

        using var groupResponse = await client.GetAsync($"/api/customer/addresses?group={world.GroupRef}", Ct);
        var groupJson = await groupResponse.Content.ReadAsStringAsync(Ct);
        var otherGroup = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.OtherGroupRef}");
        var forgedList = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={forged}");
        var bareId = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, $"/api/customer/addresses?group={world.GroupId}");
        var none = await CustomerApi.GetAsync<List<CustomerAddressResponse>>(Services, client, "/api/customer/addresses");

        Assert.Contains("IT Park", groupJson);
        Assert.DoesNotContain("Bank Markaziy", groupJson);
        Assert.DoesNotContain("Yopilgan manzil", groupJson); // inactive
        Assert.DoesNotContain(CustomerApi.AddressContactName, groupJson);
        Assert.DoesNotContain(CustomerApi.AddressContactPhone, groupJson);
        Assert.Equal([world.OtherGroupAddressId], otherGroup.Select(address => address.Id));
        Assert.Empty(forgedList);
        Assert.Empty(bareId);
        Assert.Empty(none);
    }

    /// <summary>Changing the address in the profile follows the same rule.</summary>
    [Fact]
    public async Task ProfileAddress_MustBelongToTheSignedGroup()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var otherGroupsAddress = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = world.OtherGroupAddressId, group = world.GroupRef }, Ct);
        using var withoutGroup = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = world.OtherGroupAddressId }, Ct);
        using var inactive = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = world.InactiveAddressId, group = world.GroupRef }, Ct);
        using var fromItsGroup = await client.PatchAsJsonAsync("/api/customer/profile", new { addressId = world.OtherGroupAddressId, group = world.OtherGroupRef }, Ct);

        await CustomerApi.AssertProblemAsync(otherGroupsAddress, HttpStatusCode.BadRequest, "address_not_in_group");
        await CustomerApi.AssertProblemAsync(withoutGroup, HttpStatusCode.BadRequest, "address_not_in_group");
        await CustomerApi.AssertProblemAsync(inactive, HttpStatusCode.BadRequest, "address_not_in_group");
        Assert.Equal(world.OtherGroupAddressId, (await CustomerApi.ReadAsync<CustomerMeResponse>(Services, fromItsGroup)).Profile!.Address!.Id);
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

    /// <summary>Step 18: English is picked in the Mini App profile and the profile answers with it.</summary>
    [Fact]
    public async Task Profile_Language_CanBeEnglish()
    {
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await client.PatchAsJsonAsync("/api/customer/profile", new { language = "en" }, Ct);
        using var unknown = await client.PatchAsJsonAsync("/api/customer/profile", new { language = "fr" }, Ct);

        var me = await CustomerApi.ReadAsync<CustomerMeResponse>(Services, response);
        Assert.Equal(Language.En, me.User.Language);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var body = await client.GetStringAsync("/api/customer/me", Ct);
        Assert.Contains("\"language\":\"en\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoAddressRequest_IsGone_TheCustomerAddsTheirOwnAddressInstead()
    {
        // Step 9: "Mening ofisim yo'q" (a message to the cook) is replaced by a personal address on the map.
        var world = await CustomerApi.SeedWorldAsync(Services);
        var customer = await CustomerApi.CustomerAsync(Services, world, withAddress: false);
        using var client = fixture.CreateClient(customer.Token);

        using var response = await client.PostAsJsonAsync("/api/customer/address-request", new { comment = "Chilonzor", group = world.GroupRef }, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(Services), world.Cook.OwnerTelegramId));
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
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookCustomers.IgnoreQueryFilters()
            .CountAsync(profile => profile.CookId == world.Cook.CookId && profile.UserId == userId, Ct);
    }

    /// <summary>A phone customer as the cook's add writes it: a new user without Telegram and their profile.</summary>
    private static CookCustomer PhoneCustomer(CustomerWorld world, string phone) =>
        new() { CookId = world.Cook.CookId, User = new User { FirstName = "Bahrom aka", Phone = phone } };

    /// <summary>Every profile at the world's cook whose person has this phone, whoever they belong to.</summary>
    private async Task<List<long>> ProfilesWithPhoneAsync(CustomerWorld world, string phone)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookCustomers.IgnoreQueryFilters()
            .Where(profile => profile.CookId == world.Cook.CookId && profile.User.Phone == phone)
            .Select(profile => profile.Id).ToListAsync(Ct);
    }

    private async Task<bool> CanMessageAsync(long profileId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().CookCustomers.IgnoreQueryFilters()
            .Where(profile => profile.Id == profileId).Select(profile => profile.CanMessage).SingleAsync(Ct);
    }

    private async Task<string?> PhoneAsync(long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(user => user.Id == userId).Select(user => user.Phone).SingleAsync(Ct);
    }

    private async Task LedgerAsync(long cookId, long profileId, long amount)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        db.LedgerEntries.Add(new LedgerEntry { CookId = cookId, CookCustomerId = profileId, Type = LedgerEntryType.Adjustment, Amount = amount });
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>The same user as a customer of another cook too.</summary>
    private async Task<long> ProfileAtAsync(CustomerWorld world, long userId)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var profile = new CookCustomer { CookId = world.Cook.CookId, UserId = userId };
        db.CookCustomers.Add(profile);
        await db.SaveChangesAsync(Ct);
        return profile.Id;
    }

    /// <summary>Which of these profiles turned the weekly debt reminder off.</summary>
    private static async Task<JsonNode?> MeAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/customer/me", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct));
    }
}
