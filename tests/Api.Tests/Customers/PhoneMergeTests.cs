using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Tests.Shared;

namespace Oshpazim.Api.Tests.Customers;

/// <summary>
/// SPEC acceptance: a profile the cook added by phone is merged with the person's Mini App profile once they
/// open the Mini App and confirm their phone (<c>POST /api/customer/phone</c> with the signed contact).
/// </summary>
public sealed class PhoneMergeTests(ApiPostgresFixture fixture)
{
    private const string Url = "/api/customer/phone";
    private const string MergedAction = "customer.profile_merged";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum BadRequestCase
    {
        EmptyContact,
        TooLongContact,
        InvalidPhone,
    }

    [Fact]
    public async Task PhoneCustomer_IsMergedIntoTelegramProfile_AfterContactVerified()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(
            fixture.Services, cook.CookId, phone: "+998901234567", withOrder: true);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        // Telegram sends the number without "+"; the server normalizes it to E.164.
        var response = await VerifyAsync(session.Token, SignedContact(cook.BotToken, telegramId, "998901234567"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<VerifyPhoneResponse>(response);
        Assert.Equal(new VerifyPhoneResponse("+998901234567", 1), body);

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
        var cookView = await cookClient.GetAsync($"/api/cook/customers/{phoneCustomer.CookCustomerId}", Ct);
        Assert.Equal(HttpStatusCode.OK, cookView.StatusCode);
        var customer = await ReadAsync<CookCustomerResponse>(cookView);
        Assert.Equal(session.UserId, customer.UserId);
        Assert.Equal("+998901234567", customer.Phone);
    }

    [Fact]
    public async Task SamePhoneAtTwoCooks_BothProfilesMerged()
    {
        var cookC = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookE = await ApiSeed.SeedCookAsync(fixture.Services);
        var phone = ApiSeed.NextPhone();
        var atC = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookC.CookId, phone);
        var atE = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookE.CookId, phone);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cookC, telegramId);

        var response = await VerifyAsync(session.Token, SignedContact(cookC.BotToken, telegramId, phone));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new VerifyPhoneResponse(phone, 2), await ReadAsync<VerifyPhoneResponse>(response));
        foreach (var phoneCustomer in new[] { atC, atE })
        {
            var state = await ReadStateAsync(phoneCustomer, session.UserId);
            Assert.Equal(session.UserId, state.ProfileUserId);
            Assert.NotNull(state.PhoneUserDeletedAt);
            Assert.Equal(1, state.AuditRows);
        }
    }

    [Fact]
    public async Task ContactSignedByOtherBot_Returns401()
    {
        var cookC = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookE = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cookC.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cookC, telegramId);

        var response = await VerifyAsync(session.Token, SignedContact(cookE.BotToken, telegramId, phoneCustomer.Phone));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
    }

    [Fact]
    public async Task ContactOfAnotherTelegramUser_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);

        var otherUsersContact = SignedContact(cook.BotToken, ApiSeed.NextTelegramId(), phoneCustomer.Phone);
        var response = await VerifyAsync(session.Token, otherUsersContact);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
    }

    [Fact]
    public async Task ProfileConflict_LeavesPhoneProfileUnmerged()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        var ownProfileId = await ApiSeed.SeedCustomerProfileAsync(fixture.Services, cook.CookId, session.UserId);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId, withOrder: true);

        var response = await VerifyAsync(session.Token, SignedContact(cook.BotToken, telegramId, phoneCustomer.Phone));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new VerifyPhoneResponse(phoneCustomer.Phone, 0), await ReadAsync<VerifyPhoneResponse>(response));
        var state = await ReadStateAsync(phoneCustomer, session.UserId);
        Assert.Equal(Unchanged(phoneCustomer) with { TelegramUserPhone = phoneCustomer.Phone }, state);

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

        var response = await VerifyAsync(session.Token, SignedContact(cook.BotToken, telegramId, phone));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new VerifyPhoneResponse(phone, 1), await ReadAsync<VerifyPhoneResponse>(response));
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
        var response = await VerifyAsync(session.Token, SignedContact(cook.BotToken, telegramId, "298123456"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new VerifyPhoneResponse("+298123456", 0), await ReadAsync<VerifyPhoneResponse>(response));
        Assert.Equal(
            Unchanged(uzbekPhoneCustomer) with { TelegramUserPhone = "+298123456" },
            await ReadStateAsync(uzbekPhoneCustomer, session.UserId));
    }

    [Fact]
    public async Task RepeatVerification_IsIdempotent()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        var contact = SignedContact(cook.BotToken, telegramId, phoneCustomer.Phone);

        var first = await VerifyAsync(session.Token, contact);
        Assert.Equal(new VerifyPhoneResponse(phoneCustomer.Phone, 1), await ReadAsync<VerifyPhoneResponse>(first));
        var afterFirst = await ReadStateAsync(phoneCustomer, session.UserId);

        var second = await VerifyAsync(session.Token, contact);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(new VerifyPhoneResponse(phoneCustomer.Phone, 0), await ReadAsync<VerifyPhoneResponse>(second));
        Assert.Equal(afterFirst, await ReadStateAsync(phoneCustomer, session.UserId));
        Assert.Equal(session.UserId, afterFirst.ProfileUserId);
        Assert.Equal(1, afterFirst.AuditRows);
    }

    [Theory]
    [InlineData(BadRequestCase.EmptyContact)]
    [InlineData(BadRequestCase.TooLongContact)]
    [InlineData(BadRequestCase.InvalidPhone)]
    public async Task InvalidRequest_Returns400(BadRequestCase badRequest)
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        var contact = badRequest switch
        {
            BadRequestCase.EmptyContact => "",
            BadRequestCase.TooLongContact => new string('a', 8193),
            _ => SignedContact(cook.BotToken, telegramId, "12"),
        };

        var response = await VerifyAsync(session.Token, contact);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task InactiveBot_Returns401()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var phoneCustomer = await ApiSeed.SeedPhoneCustomerAsync(fixture.Services, cook.CookId);
        var telegramId = ApiSeed.NextTelegramId();
        var session = await LoginAsync(cook, telegramId);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE cook_bots SET status = 'disabled' WHERE bot_id = {cook.BotId}", Ct);
        }

        var response = await VerifyAsync(session.Token, SignedContact(cook.BotToken, telegramId, phoneCustomer.Phone));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Unchanged(phoneCustomer), await ReadStateAsync(phoneCustomer, session.UserId));
    }

    [Fact]
    public async Task PhoneVerification_NeverLogsContactOrPhone()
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
        var login = await factory.CreateClient().PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, telegramId) },
            Ct);
        var session = await ReadAsync<MiniAppLoginResponse>(login);

        var digits = phoneCustomer.Phone.TrimStart('+');
        var contacts = new[]
        {
            SignedContact(other.BotToken, telegramId, digits),
            SignedContact(cook.BotToken, ApiSeed.NextTelegramId(), digits),
            SignedContact(cook.BotToken, telegramId, "12"),
            SignedContact(cook.BotToken, telegramId, digits),
        };
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.Token);
        var statuses = new List<HttpStatusCode>();
        foreach (var contact in contacts)
        {
            statuses.Add((await client.PostAsJsonAsync(Url, new { contact }, Ct)).StatusCode);
        }

        Assert.Equal(
            [HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.OK],
            statuses);
        var entries = logs.Entries;
        Assert.Contains(entries, entry => entry.StartsWith("[Debug]", StringComparison.Ordinal) || entry.StartsWith("[Trace]", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Contains("Phone verification rejected", StringComparison.Ordinal));
        foreach (var secret in contacts.Append(digits).Append(cook.BotToken).Append(other.BotToken))
        {
            Assert.DoesNotContain(entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    /// <summary>A phone customer's state before any merge: own profile, not deleted, no audit, Telegram user without a phone.</summary>
    private static MergeState Unchanged(SeededPhoneCustomer phoneCustomer) =>
        new(phoneCustomer.UserId, null, null, 0);

    private async Task<MergeState> ReadStateAsync(SeededPhoneCustomer phoneCustomer, long telegramUserId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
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

    private async Task<MiniAppLoginResponse> LoginAsync(SeededCook cook, long telegramId)
    {
        using var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/miniapp",
            new { botId = cook.BotId, initData = MiniAppLoginTests.SignedInitData(cook.BotToken, telegramId) },
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<MiniAppLoginResponse>(response);
    }

    /// <summary>The raw <c>requestContact</c> response as the Mini App receives it, signed with the bot's token.</summary>
    private static string SignedContact(string botToken, long telegramId, string phoneNumber) =>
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

    private async Task<HttpResponseMessage> VerifyAsync(string token, string contact)
    {
        using var client = fixture.CreateClient(token);
        return await client.PostAsJsonAsync(Url, new { contact }, Ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(Ct), Web)!;

    private static long UserIdIn(string? json)
    {
        Assert.NotNull(json);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("user_id").GetInt64();
    }

    private sealed record MergeState(long ProfileUserId, DateTimeOffset? PhoneUserDeletedAt, string? TelegramUserPhone, int AuditRows);
}
