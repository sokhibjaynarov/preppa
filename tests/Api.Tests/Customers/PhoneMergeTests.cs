using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Tests.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// SPEC acceptance: a profile the cook added by phone is merged with the person's Mini App profile once they
/// open the Mini App and confirm their phone. The Mini App's <c>POST /api/customer/phone</c> only starts a pending
/// verification; the proof is the contact message Telegram delivers to the cook bot's webhook (<c>POST /tg/{botId}</c>),
/// sent by the same Telegram user whose contact it is.
/// </summary>
public sealed class PhoneMergeTests(ApiPostgresFixture fixture)
{
    private const string StartUrl = "/api/customer/phone";
    private const string SecretHeader = "X-Telegram-Bot-Api-Secret-Token";
    private const string MergedAction = "customer.profile_merged";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static long _nextUpdateId = 500_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum IgnoredContact
    {
        AnotherPersonsContact,
        ContactWithoutUserId,
        GroupChat,
        SentByBot,
        Forwarded,
        ViaBot,
        ChatIsNotSender,
        EditedMessage,
    }

    [Fact]
    public async Task PhoneCustomer_IsMergedIntoTelegramProfile_AfterContactReachesBotWebhook()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(
            fixture.Services, cook.CookId, phone: "+998901234567", withOrder: true);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        var before = DateTimeOffset.UtcNow;
        using var start = await StartAsync(session.Token);
        var after = DateTimeOffset.UtcNow;

        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
        var pending = await ReadAsync<PendingBody>(start);
        Assert.Equal("pending", pending.Status);
        Assert.InRange(pending.ExpiresAt, before.AddMinutes(10).AddSeconds(-1), after.AddMinutes(10).AddSeconds(1));
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));

        // Telegram sends the number without "+"; the server normalizes it to E.164.
        using var webhook = await WebhookAsync(cook, ContactUpdate(telegramId, telegramId, "998901234567"));

        Assert.Equal(HttpStatusCode.OK, webhook.StatusCode);
        var verifiedAt = Assert.Single(await VerifiedAtAsync(session.UserId, cook.BotId));
        Assert.NotNull(verifiedAt);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var profile = await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(c => c.Id == phoneCustomer.CookCustomerId, Ct);
        Assert.Equal(session.UserId, profile.UserId);
        Assert.Equal(cook.CookId, profile.CookId);

        var order = await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(o => o.Id == phoneCustomer.OrderId, Ct);
        Assert.Equal(phoneCustomer.CookCustomerId, order.CookCustomerId);

        var telegramUser = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(u => u.Id == session.UserId, Ct);
        Assert.Equal("+998901234567", telegramUser.Phone);
        var phoneUser = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(u => u.Id == phoneCustomer.UserId, Ct);
        Assert.NotNull(phoneUser.DeletedAt);

        var audit = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(e => e.Action == MergedAction
                && e.EntityId == phoneCustomer.CookCustomerId.ToString(CultureInfo.InvariantCulture), Ct);
        Assert.Equal(AuditActorType.System, audit.ActorType);
        Assert.Null(audit.ActorUserId);
        Assert.Equal(cook.CookId, audit.CookId);
        Assert.Equal("cook_customer", audit.Entity);
        Assert.Equal(phoneCustomer.UserId, UserIdIn(audit.Before));
        Assert.Equal(session.UserId, UserIdIn(audit.After));

        // The cook's own view of the customer now points at the Telegram user.
        var cookToken = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token;
        using var cookClient = fixture.CreateClient(cookToken);
        using var cookView = await cookClient.GetAsync($"/api/cook/customers/{phoneCustomer.CookCustomerId}", Ct);
        Assert.Equal(HttpStatusCode.OK, cookView.StatusCode);
        var customer = await ReadAsync<CookCustomerResponse>(cookView);
        Assert.Equal(session.UserId, customer.UserId);
        Assert.Equal("+998901234567", customer.Phone);
    }

    [Fact]
    public async Task ForgedContactPostedToMiniAppEndpoint_OnlyStartsPending_AndMergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        // Even a contact correctly signed the old (undocumented) way with the bot token proves nothing.
        var contact = OldStyleSignedContact(cook.BotToken, telegramId, phoneCustomer.Phone.TrimStart('+'));
        using var client = fixture.CreateClient(session.Token);
        using var response = await client.PostAsJsonAsync(StartUrl, new { contact }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("pending", (await ReadAsync<PendingBody>(response)).Status);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    public async Task WebhookWithMissingOrWrongSecret_Returns401_AndMergesNothing(string? secret)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);

        using var response = await WebhookAsync(
            cook.BotId, secret, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task WebhookWithAnotherBotsSecret_Returns401_AndMergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);

        using var response = await WebhookAsync(
            cook.BotId, other.WebhookSecret, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task WebhookForUnknownBot_Returns401_AndMergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);

        // A real bot's secret on a bot id that does not exist.
        using var response = await WebhookAsync(
            botId: 999_999_999_999, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task WebhookForInactiveBot_Returns401_AndMergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);
        await DisableBotAsync(cook.BotId);

        using var response = await WebhookAsync(cook, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"update_id":1,"message":{"from":{"id":"x"}}}""")]
    public async Task WebhookWithMalformedUpdate_Returns200_SoTelegramStopsRedelivering(string body)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        using var response = await WebhookAsync(cook, body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("""{"update_id":1}""")]
    [InlineData("""{"update_id":2,"message":{"message_id":1,"date":1,"chat":{"id":5,"type":"private"},"from":{"id":5,"is_bot":false,"first_name":"A"},"text":"/start"}}""")]
    [InlineData("""{"update_id":3,"callback_query":{"id":"1","from":{"id":5,"is_bot":false,"first_name":"A"}}}""")]
    [InlineData("""{"update_id":4,"my_chat_member":{"chat":{"id":-5,"type":"group"}}}""")]
    public async Task WebhookWithOtherUpdates_Returns200(string body)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);

        using var response = await WebhookAsync(cook, body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(IgnoredContact.AnotherPersonsContact)]
    [InlineData(IgnoredContact.ContactWithoutUserId)]
    [InlineData(IgnoredContact.GroupChat)]
    [InlineData(IgnoredContact.SentByBot)]
    [InlineData(IgnoredContact.Forwarded)]
    [InlineData(IgnoredContact.ViaBot)]
    [InlineData(IgnoredContact.ChatIsNotSender)]
    [InlineData(IgnoredContact.EditedMessage)]
    public async Task ContactThatDoesNotProveOwnership_Returns200_AndMergesNothing(IgnoredContact kind)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);
        var digits = phoneCustomer.Phone.TrimStart('+');

        var update = kind switch
        {
            IgnoredContact.AnotherPersonsContact => ContactUpdate(telegramId, ApiSeed.NextTelegramId(), digits),
            IgnoredContact.ContactWithoutUserId => ContactUpdate(telegramId, contactUserId: null, digits),
            IgnoredContact.GroupChat => ContactUpdate(telegramId, telegramId, digits, chatType: "group"),
            IgnoredContact.SentByBot => ContactUpdate(telegramId, telegramId, digits, fromIsBot: true),

            // The user's own old contact message, forwarded: Telegram keeps contact.user_id, but the number
            // may have been reassigned to someone else since it was shared.
            IgnoredContact.Forwarded => ContactUpdate(telegramId, telegramId, digits, forwarded: true),
            IgnoredContact.ViaBot => ContactUpdate(telegramId, telegramId, digits, viaBot: true),
            IgnoredContact.ChatIsNotSender => ContactUpdate(telegramId, telegramId, digits, chatId: ApiSeed.NextTelegramId()),
            _ => ContactUpdate(telegramId, telegramId, digits, updateField: "edited_message"),
        };
        using var response = await WebhookAsync(cook, update);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task ContactWithoutPendingRequest_MergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        using var response = await WebhookAsync(cook, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Empty(await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task ContactFromUnknownTelegramUser_Returns200()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var stranger = ApiSeed.NextTelegramId();

        using var response = await WebhookAsync(cook, ContactUpdate(stranger, stranger, "998901234567"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ContactAfterPendingExpired_MergesNothing()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);

        // The request was started 10 minutes and 1 second ago.
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var updated = await db.Database.ExecuteSqlAsync($"""
                UPDATE phone_verification_requests
                SET expires_at = expires_at - interval '10 minutes 1 second',
                    created_at = created_at - interval '10 minutes 1 second'
                WHERE user_id = {session.UserId} AND bot_id = {cook.BotId}
                """, Ct);
            Assert.Equal(1, updated);
        }

        using var response = await WebhookAsync(cook, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public async Task ContactAtExpiryBoundary_CountsOnlyBeforeExpiresAt(int microsecondsAfterExpiry, bool merges)
    {
        // The server's clock: started on a whole second, then moved to the boundary before the contact arrives.
        var started = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var clock = new ManualTimeProvider(started);
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        var cook = await ApiSeed.SeedCookAsync(factory.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(factory.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        using var anonymous = factory.CreateClient();
        using var login = await anonymous.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, telegramId) },
            Ct);
        var session = await ReadAsync<MiniAppLoginResponse>(login);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.Token);
        using var start = await client.PostAsync(StartUrl, content: null, Ct);
        var expiresAt = (await ReadAsync<PendingBody>(start)).ExpiresAt;
        Assert.Equal(started.AddMinutes(10), expiresAt);

        clock.UtcNow = expiresAt.AddTicks(microsecondsAfterExpiry * TimeSpan.TicksPerMicrosecond);
        using var request = WebhookRequest(cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, phoneCustomer.Phone.TrimStart('+')));
        using var response = await anonymous.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = await ReadStateAsync(phoneCustomer, session.UserId, factory.Services);
        var verifiedAt = Assert.Single(await VerifiedAtAsync(session.UserId, cook.BotId));
        if (merges)
        {
            Assert.Equal(session.UserId, state.ProfileUserId);
            Assert.NotNull(verifiedAt);
        }
        else
        {
            Assert.Equal(Unchanged(phoneCustomer), state);
            Assert.Null(verifiedAt);
        }
    }

    [Fact]
    public async Task PendingStartedThroughBotA_ContactArrivesAtBotB_MergesNothing()
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookB = await ApiSeed.SeedCookAsync(fixture.Services);
        var phone = ApiSeed.NextPhone();
        var atA = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookA.CookId, phone);
        var atB = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookB.CookId, phone);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cookA, telegramId);
        await StartPendingAsync(session.Token);

        using var response = await WebhookAsync(cookB, ContactUpdate(telegramId, telegramId, phone.TrimStart('+')));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Unchanged(atA), await ReadStateAsync(atA, session.UserId));
        Assert.Equal(Unchanged(atB), await ReadStateAsync(atB, session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cookA.BotId));
        Assert.Empty(await VerifiedAtAsync(session.UserId, cookB.BotId));
    }

    /// <summary>
    /// The phone is verified at every cook (step 6 decision): a contact sent to cook C's bot merges only C's phone
    /// profile; E's stays as the cook added it until the person verifies through E's bot too.
    /// </summary>
    [Fact]
    public async Task SamePhoneAtTwoCooks_EachProfileMergesOnlyThroughItsOwnCooksBot()
    {
        var cookC = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookE = await ApiSeed.SeedCookAsync(fixture.Services);
        var phone = ApiSeed.NextPhone();
        var atC = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookC.CookId, phone);
        var atE = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookE.CookId, phone);
        var telegramId = ApiSeed.NextTelegramId();
        var sessionC = await LoginAsync(cookC, telegramId);

        await VerifyThroughBotAsync(cookC, sessionC, telegramId, phone.TrimStart('+'));

        var mergedC = await ReadStateAsync(atC, sessionC.UserId);
        Assert.Equal(sessionC.UserId, mergedC.ProfileUserId);
        Assert.NotNull(mergedC.PhoneUserDeletedAt);
        Assert.Equal(1, mergedC.AuditRows);
        Assert.Equal(Unchanged(atE) with { TelegramUserPhone = phone }, await ReadStateAsync(atE, sessionC.UserId));

        var sessionE = await LoginAsync(cookE, telegramId);
        Assert.Equal(sessionC.UserId, sessionE.UserId);
        await VerifyThroughBotAsync(cookE, sessionE, telegramId, phone.TrimStart('+'));

        var mergedE = await ReadStateAsync(atE, sessionE.UserId);
        Assert.Equal(sessionE.UserId, mergedE.ProfileUserId);
        Assert.NotNull(mergedE.PhoneUserDeletedAt);
        Assert.Equal(1, mergedE.AuditRows);
        Assert.Equal(1, (await ReadStateAsync(atC, sessionC.UserId)).AuditRows); // C's merge is not repeated
    }

    [Fact]
    public async Task ProfileConflict_LeavesPhoneProfileUnmerged()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        var ownProfileId = await ApiSeed.SeedCustomerProfileAsync(fixture.Services, cook.CookId, session.UserId);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId, withOrder: true);

        await VerifyThroughBotAsync(cook, session, telegramId, phoneCustomer.Phone.TrimStart('+'));

        var state = await ReadStateAsync(phoneCustomer, session.UserId);
        Assert.Equal(Unchanged(phoneCustomer) with { TelegramUserPhone = phoneCustomer.Phone }, state);
        Assert.NotNull(Assert.Single(await VerifiedAtAsync(session.UserId, cook.BotId)));

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var ownProfile = await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(c => c.Id == ownProfileId, Ct);
        Assert.Equal(session.UserId, ownProfile.UserId);
        var order = await db.Orders.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .SingleAsync(o => o.Id == phoneCustomer.OrderId, Ct);
        Assert.Equal(phoneCustomer.CookCustomerId, order.CookCustomerId);
    }

    [Fact]
    public async Task SamePhoneTwiceAtOneCook_MergesFirstAndSkipsSecond()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phone = ApiSeed.NextPhone();
        var first = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId, phone);
        var second = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId, phone);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        await VerifyThroughBotAsync(cook, session, telegramId, phone.TrimStart('+'));

        var merged = await ReadStateAsync(first, session.UserId);
        Assert.Equal(session.UserId, merged.ProfileUserId);
        Assert.NotNull(merged.PhoneUserDeletedAt);
        Assert.Equal(Unchanged(second) with { TelegramUserPhone = phone }, await ReadStateAsync(second, session.UserId));
    }

    [Fact]
    public async Task NineDigitInternationalContact_DoesNotMergeUzbekNumberEndingInThoseDigits()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var uzbekPhoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId, phone: "+998298123456");
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        // Telegram's phone_number is always international: 298123456 is a Faroe Islands number, not +998 29 812 34 56.
        await VerifyThroughBotAsync(cook, session, telegramId, "298123456");

        Assert.Equal(
            Unchanged(uzbekPhoneCustomer) with { TelegramUserPhone = "+298123456" },
            await ReadStateAsync(uzbekPhoneCustomer, session.UserId));
    }

    [Fact]
    public async Task InvalidPhoneInContact_IsIgnored()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await StartPendingAsync(session.Token);

        using var response = await WebhookAsync(cook, ContactUpdate(telegramId, telegramId, "12"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(await TelegramUserPhoneAsync(session.UserId));
        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task RepeatVerification_AndTelegramRetry_AreIdempotent()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        var digits = phoneCustomer.Phone.TrimStart('+');

        var update = await VerifyThroughBotAsync(cook, session, telegramId, digits);
        var afterFirst = await ReadStateAsync(phoneCustomer, session.UserId);
        Assert.Equal(session.UserId, afterFirst.ProfileUserId);
        Assert.Equal(1, afterFirst.AuditRows);

        // Telegram redelivers the same update: the request is already verified.
        using (var retry = await WebhookAsync(cook, update))
        {
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        }

        Assert.Equal(afterFirst, await ReadStateAsync(phoneCustomer, session.UserId));

        // The customer verifies again later: a new pending request, a new contact, nothing left to move.
        await VerifyThroughBotAsync(cook, session, telegramId, digits);

        Assert.Equal(afterFirst, await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.NotNull(Assert.Single(await VerifiedAtAsync(session.UserId, cook.BotId)));
    }

    [Fact]
    public async Task StartingAgain_ResetsPendingRequest()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await VerifyThroughBotAsync(cook, session, telegramId, ApiSeed.NextPhone().TrimStart('+'));
        Assert.NotNull(Assert.Single(await VerifiedAtAsync(session.UserId, cook.BotId)));

        await StartPendingAsync(session.Token);

        Assert.Equal([null], await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task InactiveSessionBot_StartReturns401()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await DisableBotAsync(cook.BotId);

        using var response = await StartAsync(session.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await VerifiedAtAsync(session.UserId, cook.BotId));
    }

    [Fact]
    public async Task SessionBotOfAnotherCook_StartReturns401()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var other = await ApiSeed.SeedCookAsync(fixture.Services);
        var session = await LoginAsync(cook, ApiSeed.NextTelegramId());

        // A token for this cook that names another cook's bot.
        var token = fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(session.UserId, ApiSeed.NextTelegramId(), cook.CookId, other.BotId, [Roles.Customer]).Token;
        using var response = await StartAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await VerifiedAtAsync(session.UserId, other.BotId));
    }

    [Fact]
    public async Task PhoneVerification_NeverLogsContactPhoneOrSecrets()
    {
        // Own host on the shared database: other tests' logs do not mix in, and Trace shows everything.
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(logs);
            logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
        }));

        var cook = await ApiSeed.SeedCookAsync(factory.Services);
        var other = await ApiSeed.SeedCookAsync(factory.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(factory.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        using var anonymous = factory.CreateClient();
        using var login = await anonymous.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, telegramId) },
            Ct);
        var session = await ReadAsync<MiniAppLoginResponse>(login);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.Token);

        var digits = phoneCustomer.Phone.TrimStart('+');
        var forged = OldStyleSignedContact(cook.BotToken, telegramId, digits);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(StartUrl, new { contact = forged }, Ct)).StatusCode);

        var otherPerson = ApiSeed.NextTelegramId();
        var deliveries = new (long BotId, string Secret, string Update, HttpStatusCode Expected)[]
        {
            (cook.BotId, other.WebhookSecret, ContactUpdate(telegramId, telegramId, digits), HttpStatusCode.Unauthorized),
            (cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, otherPerson, digits), HttpStatusCode.OK),
            (cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, digits, chatType: "group"), HttpStatusCode.OK),
            (cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, "12"), HttpStatusCode.OK),
            (other.BotId, other.WebhookSecret, ContactUpdate(telegramId, telegramId, digits), HttpStatusCode.OK),
            (cook.BotId, cook.WebhookSecret, "{\"update_id\":" + digits, HttpStatusCode.OK),
            (cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, digits, forwarded: true), HttpStatusCode.OK),
            (cook.BotId, cook.WebhookSecret, ContactUpdate(telegramId, telegramId, digits), HttpStatusCode.OK),
        };
        var statuses = new List<HttpStatusCode>();
        foreach (var delivery in deliveries)
        {
            using var request = WebhookRequest(delivery.BotId, delivery.Secret, delivery.Update);
            using var response = await anonymous.SendAsync(request, Ct);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal(deliveries.Select(delivery => delivery.Expected), statuses);
        Assert.Equal(session.UserId, (await ReadStateAsync(phoneCustomer, session.UserId, factory.Services)).ProfileUserId);
        var entries = logs.Entries;
        Assert.Contains(entries, entry => entry.StartsWith("[Debug]", StringComparison.Ordinal) || entry.StartsWith("[Trace]", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Contains("Bot webhook", StringComparison.Ordinal) && entry.Contains("ignored", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Contains("Bot webhook", StringComparison.Ordinal) && entry.Contains("rejected", StringComparison.Ordinal));
        var secrets = new[] { digits, phoneCustomer.Phone, forged, cook.BotToken, other.BotToken, cook.WebhookSecret, other.WebhookSecret }
            .Concat(deliveries.Select(delivery => delivery.Update));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    /// <summary>A phone customer's state before any merge: own profile, not deleted, no audit, Telegram user without a phone.</summary>
    private static MergeState Unchanged(SeededPhoneCustomer phoneCustomer) =>
        new(phoneCustomer.UserId, null, null, 0);

    private Task<MergeState> ReadStateAsync(SeededPhoneCustomer phoneCustomer, long telegramUserId) =>
        ReadStateAsync(phoneCustomer, telegramUserId, fixture.Services);

    private static async Task<MergeState> ReadStateAsync(
        SeededPhoneCustomer phoneCustomer, long telegramUserId, IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var profileUserId = await db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name])
            .Where(c => c.Id == phoneCustomer.CookCustomerId).Select(c => c.UserId).SingleAsync(Ct);
        var deletedAt = await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(u => u.Id == phoneCustomer.UserId).Select(u => u.DeletedAt).SingleAsync(Ct);
        var telegramUserPhone = await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(u => u.Id == telegramUserId).Select(u => u.Phone).SingleAsync(Ct);
        var entityId = phoneCustomer.CookCustomerId.ToString(CultureInfo.InvariantCulture);
        var auditRows = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(e => e.Action == MergedAction && e.EntityId == entityId, Ct);
        return new MergeState(profileUserId, deletedAt, telegramUserPhone, auditRows);
    }

    private async Task<string?> TelegramUserPhoneAsync(long userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        return await db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(u => u.Id == userId).Select(u => u.Phone).SingleAsync(Ct);
    }

    /// <summary><c>verified_at</c> of the user's request at the bot: empty when there is none, [null] while pending.</summary>
    private async Task<DateTimeOffset?[]> VerifiedAtAsync(long userId, long botId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var rows = await db.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT verified_at AS "Value" FROM phone_verification_requests
            WHERE user_id = {userId} AND bot_id = {botId}
            """).ToListAsync(Ct);
        return [.. rows];
    }

    private async Task DisableBotAsync(long botId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await db.Database.ExecuteSqlAsync($"UPDATE cook_bots SET status = 'disabled' WHERE bot_id = {botId}", Ct);
    }

    private async Task<MiniAppLoginResponse> LoginAsync(SeededCook cook, long telegramId)
    {
        using var client = fixture.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, telegramId) },
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<MiniAppLoginResponse>(response);
    }

    /// <summary>The Mini App's <c>requestContact</c> callback: no body.</summary>
    private async Task<HttpResponseMessage> StartAsync(string token)
    {
        using var client = fixture.CreateClient(token);
        return await client.PostAsync(StartUrl, content: null, Ct);
    }

    private async Task StartPendingAsync(string token)
    {
        using var response = await StartAsync(token);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    /// <summary>The whole flow: the Mini App starts the request, then the user's own contact reaches the bot. Returns the update.</summary>
    private async Task<string> VerifyThroughBotAsync(
        SeededCook cook, MiniAppLoginResponse session, long telegramId, string phoneNumber)
    {
        await StartPendingAsync(session.Token);
        var update = ContactUpdate(telegramId, telegramId, phoneNumber);
        using var response = await WebhookAsync(cook, update);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return update;
    }

    private Task<HttpResponseMessage> WebhookAsync(SeededCook cook, string update) =>
        WebhookAsync(cook.BotId, cook.WebhookSecret, update);

    private async Task<HttpResponseMessage> WebhookAsync(long botId, string? secret, string update)
    {
        using var client = fixture.CreateClient();
        using var request = WebhookRequest(botId, secret, update);
        return await client.SendAsync(request, Ct);
    }

    private static HttpRequestMessage WebhookRequest(long botId, string? secret, string update)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/tg/{botId}")
        {
            Content = new StringContent(update, Encoding.UTF8, "application/json"),
        };
        if (secret is not null)
        {
            request.Headers.Add(SecretHeader, secret);
        }

        return request;
    }

    /// <summary>
    /// A Telegram <c>message</c> update carrying a shared contact, shaped like the Bot API sends it when the user
    /// answers the Mini App's <c>requestContact</c>.
    /// </summary>
    private static string ContactUpdate(
        long fromId,
        long? contactUserId,
        string phoneNumber,
        string chatType = "private",
        bool fromIsBot = false,
        bool forwarded = false,
        bool viaBot = false,
        long? chatId = null,
        string updateField = "message")
    {
        var contact = new Dictionary<string, object> { ["phone_number"] = phoneNumber, ["first_name"] = "Test" };
        if (contactUserId is not null)
        {
            contact["user_id"] = contactUserId.Value;
        }

        var message = new Dictionary<string, object>
        {
            ["message_id"] = 17,
            ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["from"] = new Dictionary<string, object>
            {
                ["id"] = fromId,
                ["is_bot"] = fromIsBot,
                ["first_name"] = "Test",
                ["language_code"] = "uz",
            },
            ["chat"] = new Dictionary<string, object>
            {
                ["id"] = chatId ?? (chatType == "private" ? fromId : -fromId),
                ["type"] = chatType,
                ["first_name"] = "Test",
            },
            ["contact"] = contact,
        };
        if (forwarded)
        {
            message["forward_origin"] = new Dictionary<string, object>
            {
                ["type"] = "user",
                ["date"] = DateTimeOffset.UtcNow.AddYears(-2).ToUnixTimeSeconds(),
                ["sender_user"] = new Dictionary<string, object> { ["id"] = fromId, ["is_bot"] = false, ["first_name"] = "Test" },
            };
        }

        if (viaBot)
        {
            message["via_bot"] = new Dictionary<string, object>
            {
                ["id"] = 424242,
                ["is_bot"] = true,
                ["first_name"] = "Inline",
                ["username"] = "inline_bot",
            };
        }

        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["update_id"] = Interlocked.Increment(ref _nextUpdateId),
            [updateField] = message,
        });
    }

    /// <summary>The raw <c>requestContact</c> response signed with the bot token, as step 3 first accepted it.</summary>
    private static string OldStyleSignedContact(string botToken, long telegramId, string phoneNumber) =>
        TelegramSigner.SignWebAppData(botToken, new Dictionary<string, string>
        {
            ["contact"] = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["user_id"] = telegramId,
                ["phone_number"] = phoneNumber,
                ["first_name"] = "Test",
            }),
            ["auth_date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        });

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(Ct), Web)!;

    private static long UserIdIn(string? json)
    {
        Assert.NotNull(json);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("user_id").GetInt64();
    }

    private sealed record PendingBody(string Status, DateTimeOffset ExpiresAt);

    private sealed record MergeState(long ProfileUserId, DateTimeOffset? PhoneUserDeletedAt, string? TelegramUserPhone, int AuditRows);
}
