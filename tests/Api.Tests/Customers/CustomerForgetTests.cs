using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Tests.Receipts;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Finance;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Persistence.Views;
using Preppa.Infrastructure.Users;
using Preppa.Tests.Shared;
using static Preppa.Api.Tests.Customers.ForgetApi;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// "Ma'lumotlarimni o'chirish" (SPEC "Boshqa qoidalar"): a customer's data is erased at every cook they ordered from.
/// Nothing of the person is left in any table, every order and every sum is, and their next visit is a new person's.
/// </summary>
public sealed class CustomerForgetTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task ErasedAtEveryCook_NothingOfThePersonIsLeft_AndEverySumStays()
    {
        var person = ForgetPerson.New();
        var malika = await CustomerApi.SeedWorldAsync(Services, plovLimit: 50);
        var dilnoza = await CustomerApi.SeedWorldAsync(Services, plovLimit: 50);
        using var malikaPanel = CookClient(fixture, malika.Cook);
        using var dilnozaPanel = CookClient(fixture, dilnoza.Cook);

        // At Malika's: a phone customer with an address and yesterday's order, who then comes themselves, sends a card
        // receipt and gets today's order from a courier.
        var byPhone = await person.OrderByPhoneYesterdayAsync(Services, malika, malikaPanel);
        var (client, userId, malikaProfile) = await person.EnterAsync(fixture, malika.Cook);
        Assert.Equal(byPhone.ProfileId, malikaProfile);
        await person.UseTheBotAsync(fixture, malika.Cook, client);
        var cardOrder = await person.OrderHomeAsync(Services, malika, client, payment: "card");
        var receiptKey = await ConfirmedReceiptAsync(client, malikaPanel, cardOrder);
        await CloseMenuAsync(Services, malika);
        await ForgetPerson.DeliverByCourierAsync(fixture, malika, malikaPanel, cardOrder);

        // At Dilnoza's, who reads Russian, with the new number they have by then: an order paid in part to the cook, with a
        // note, and in cash to the courier.
        await SpeaksRussianAsync(dilnoza);
        var later = person with { Phone = ApiSeed.NextPhone() };
        var (dilnozaClient, sameUser, dilnozaProfile) = await later.EnterAsync(fixture, dilnoza.Cook);
        Assert.Equal(userId, sameUser);
        await person.UseTheBotAsync(fixture, dilnoza.Cook, dilnozaClient);
        var cashOrder = await person.OrderHomeAsync(Services, dilnoza, dilnozaClient);
        await CloseMenuAsync(Services, dilnoza);
        await person.PayAsync(dilnozaPanel, dilnozaProfile, 5_000);
        await ForgetPerson.DeliverByCourierAsync(fixture, dilnoza, dilnozaPanel, cashOrder, cash: 60_000);
        dilnozaClient.Dispose();

        // And they once pressed Start in the platform bot, began a registration and blocked a bot.
        IReadOnlyCollection<string> values = [.. person.Values.Union(later.Values)];
        await StartThePlatformBotAsync(person);
        await LeaveTracesAsync(person, userId, malika);
        await Outbox.DrainedAsync(Services, person.TelegramId);

        Assert.Superset(
            new HashSet<string>
            {
                "users.first_name", "users.username", "users.phone", "users.telegram_user_id", "addresses.name", "addresses.address_text",
                "addresses.lat", "addresses.lng", "addresses.note", "orders.address_snapshot", "orders.comment", "payments.note",
                "location_requests.lat", "outbox_messages.chat_id", "outbox_messages.payload", "bot_errors.chat_id",
                "cook_registrations.display_name", "cook_registrations.phone",
            },
            (await PersonalDataScan.FindAsync(Services, values)).Select(place => place.Split(':')[0]).ToHashSet());
        var before = await SumsAsync(malika, malikaPanel, byPhone.MenuId) + await SumsAsync(dilnoza, dilnozaPanel);

        var asked = await StateAsync(Services, client);
        Assert.Equal(await NamesAsync(malika, dilnoza), asked.Cooks);
        Assert.Empty(asked.Blockers);
        await EraseAsync(client);

        Assert.Equal(before, await SumsAsync(malika, malikaPanel, byPhone.MenuId) + await SumsAsync(dilnoza, dilnozaPanel));

        // The cooks were told of the orders by name: those messages are theirs and go with the 30-day clean-up, which
        // keeps only rows with an alert key.
        var toCooks = $"chat_id IN ({malika.Cook.OwnerTelegramId}, {dilnoza.Cook.OwnerTelegramId}) AND alert_key IS NULL";
        Assert.Empty(await PersonalDataScan.FindAsync(Services, values, new Dictionary<string, string> { ["outbox_messages"] = toCooks }));
        Assert.Empty(await RowsNamingAsync(userId));

        foreach (var (panel, menuId, orderId, name) in new[]
        {
            (malikaPanel, byPhone.MenuId, byPhone.OrderId, Nameless), (malikaPanel, malika.MenuId, cardOrder, Nameless),
            (dilnozaPanel, dilnoza.MenuId, cashOrder, "Удалённый клиент"),
        })
        {
            var order = (await CustomerApi.GetAsync<MenuOrdersResponse>(Services, panel, $"/api/cook/menus/{menuId}/orders")).Orders
                .Single(row => row.Id == orderId);
            Assert.Equal((name, null, null), (order.CustomerName, order.CustomerPhone, order.Comment));
            Assert.Equal((Domain.Cooks.AddressKind.Personal, "—", null, null), (order.Address.Kind, order.Address.Name, order.Address.AddressText, order.Address.Lat));
            Assert.False(order.CanChange);
        }

        Assert.Equal(1, await WithDbAsync(Services, db => db.ReceiptDeletions.CountAsync(row => row.ObjectKey == receiptKey, Ct)));
        await AssertAuditedAsync(malikaProfile, dilnozaProfile);
        client.Dispose();
    }

    [Fact]
    public async Task TheOldToken_OpensNothing_AndTheNextVisitIsSomebodyNew()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, userId, profileId) = await person.EnterAsync(fixture, world.Cook);
        await EraseAsync(client);

        var routes = Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/customer", StringComparison.Ordinal) == true)
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Select(method => (method, endpoint.RoutePattern.RawText!)))
            .ToList();
        Assert.Contains(("POST", "/api/customer/profile"), routes);
        foreach (var (method, route) in routes)
        {
            var path = route.Replace("{id:long}", "1", StringComparison.Ordinal).Replace("{receiptId:long}", "1", StringComparison.Ordinal);
            using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = method == "GET" ? null : JsonContent.Create(new { }) };
            using var response = await client.SendAsync(request, Ct);
            await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "session_ended");
        }

        client.Dispose();
        Assert.Equal(0, await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().CountAsync(user => user.TelegramUserId == person.TelegramId, Ct)));

        // The Mini App signs in again: the phone is asked for from the start, and nothing of before is there.
        var (again, newUserId) = await person.SignInAsync(fixture, world.Cook);
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, again, "/api/customer/me");
        Assert.NotEqual(userId, newUserId);
        Assert.Equal((person.Name, null, false, null), (me.User.FirstName, me.User.Phone, me.PhoneVerified, me.Profile));
        again.Dispose();
        var (entered, _, newProfileId) = await person.EnterAsync(fixture, world.Cook);
        Assert.NotEqual(profileId, newProfileId);
        Assert.Empty((await CustomerApi.GetAsync<CustomerOrdersPage>(Services, entered, "/api/customer/orders")).Orders);
        entered.Dispose();
    }

    /// <summary>What somebody is as a cook is not a customer's data: their cook, their row and what their own bots told them stay.</summary>
    [Fact]
    public async Task ACookWhoOrdersFromAnotherCook_StaysACook()
    {
        var own = await CustomerApi.SeedWorldAsync(Services);
        var other = await CustomerApi.SeedWorldAsync(Services);
        var person = ForgetPerson.New() with { TelegramId = own.Cook.OwnerTelegramId };
        using var otherPanel = CookClient(fixture, other.Cook);
        var (client, userId, profileId) = await person.EnterAsync(fixture, other.Cook);
        Assert.Equal(own.Cook.OwnerUserId, userId);
        await person.UseTheBotAsync(fixture, other.Cook, client);
        var orderId = await person.OrderHomeAsync(Services, other, client);
        await CloseMenuAsync(Services, other);
        await person.PayAsync(otherPanel, profileId, 65_000);
        await ForgetPerson.DeliverAsync(Services, other.MenuId);

        // An order they typed in at their own kitchen for themselves, a customer's order, and the platform bot's answer.
        var ownProfile = await ApiSeed.SeedCustomerProfileAsync(Services, own.Cook.CookId, userId);
        var (_, ownOrder) = await OrderAsync(fixture, own, "Mijoz");
        await WithDbAsync(Services, db => db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.Id == ownOrder)
            .ExecuteUpdateAsync(set => set.SetProperty(order => order.CookCustomerId, ownProfile).SetProperty(order => order.CreatedBy, userId), Ct));
        await CloseMenuAsync(Services, own);
        await ForgetPerson.DeliverAsync(Services, own.MenuId);
        using var ownPanel = CookClient(fixture, own.Cook);
        await person.PayAsync(ownPanel, ownProfile, 35_000);
        await StartThePlatformBotAsync(person);
        await Outbox.DrainedAsync(Services, person.TelegramId);

        await EraseAsync(client);

        var row = await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(user => user.Id == userId, Ct));
        Assert.Equal((person.TelegramId, person.Phone, "Owner", null), (row.TelegramUserId, row.Phone, row.FirstName, row.DeletedAt));
        await ForgetPerson.OkAsync(ownPanel.GetAsync("/api/cook/today", Ct));
        var botsLeft = await WithDbAsync(Services, db => db.OutboxMessages.Where(message => message.ChatId == person.TelegramId)
            .Select(message => message.BotId).Distinct().ToListAsync(Ct));
        Assert.Equal(new[] { own.Cook.BotId, TelegramUpdates.PlatformBotId(Services) }.Order(), botsLeft.Order());

        // As a customer they are nobody, at their own kitchen too; what they did there as the cook stays theirs.
        Assert.Equal((Nameless, true), ((await OwnerOfAsync(Services, profileId)).Name, (await OwnerOfAsync(Services, profileId)).IsDeleted));
        Assert.True((await OwnerOfAsync(Services, ownProfile)).IsDeleted);
        var madeBy = await WithDbAsync(Services, db => db.Orders.IgnoreQueryFilters([TenantFilter.Name]).Where(order => order.Id == orderId || order.Id == ownOrder)
            .ToDictionaryAsync(order => order.Id, order => order.CreatedBy, Ct));
        Assert.Equal((false, true), (madeBy[orderId] == userId, madeBy[ownOrder] == userId));
        Assert.Empty(await PersonalDataScan.FindAsync(Services, person.Values, new Dictionary<string, string>
        {
            ["users"] = $"id = {userId}",
            ["outbox_messages"] = $"chat_id = {person.TelegramId} OR chat_id = {other.Cook.OwnerTelegramId}",
        }));

        // They are still somebody here, so the token lives; the first entry begins from the phone.
        var me = await CustomerApi.GetAsync<CustomerMeResponse>(Services, client, "/api/customer/me");
        Assert.Equal((false, null), (me.PhoneVerified, me.Profile));
        client.Dispose();
    }

    public enum Role
    {
        Admin,
        TakingACookOver,
        LetTheHandoverExpire,
    }

    [Theory]
    [InlineData(Role.Admin, true)]
    [InlineData(Role.TakingACookOver, true)]
    [InlineData(Role.LetTheHandoverExpire, false)]
    public async Task SomebodyWithAnotherRole_KeepsTheirOwnRow(Role role, bool keeps)
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, userId, profileId) = await person.EnterAsync(fixture, world.Cook);
        await GiveAsync(role, userId, world);

        await EraseAsync(client);

        client.Dispose();
        Assert.Equal((Nameless, true), ((await OwnerOfAsync(Services, profileId)).Name, (await OwnerOfAsync(Services, profileId)).IsDeleted));
        var row = await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(user => user.Id == userId, Ct));
        Assert.Equal(
            keeps ? (person.TelegramId, person.Phone, person.Name, false) : ((long?)null, null, "—", true),
            (row.TelegramUserId, row.Phone, row.FirstName, row.DeletedAt is not null));
        Assert.Equal(
            role == Role.TakingACookOver,
            await WithDbAsync(Services, db => db.RegistrationDrafts.AnyAsync(draft => draft.UserId == userId, Ct)));
    }

    /// <summary>The number is the other cook's own record of somebody they added by hand.</summary>
    [Fact]
    public async Task AnotherCooksPhoneCustomer_WithTheSameNumber_StaysTheirs()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var neighbour = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, _) = await person.EnterAsync(fixture, world.Cook);
        var theirs = await ApiSeed.SeedPhoneCustomerAsync(Services, neighbour.Cook.CookId, person.Phone);

        await EraseAsync(client);

        client.Dispose();
        Assert.Equal((theirs.UserId, "Bahrom aka", person.Phone, false), await OwnerOfAsync(Services, theirs.CookCustomerId));
    }

    [Fact]
    public async Task ASecondRequest_ErasesNothingMore()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, userId, profileId) = await person.EnterAsync(fixture, world.Cook);
        client.Dispose();
        var eraser = Services.GetRequiredService<CustomerEraser>();

        Assert.Equal(ForgetOutcome.Forgotten, (await eraser.ForgetAsync(userId, Ct)).Outcome);
        var nameless = await OwnerOfAsync(Services, profileId);
        Assert.Equal(ForgetOutcome.Forgotten, (await eraser.ForgetAsync(userId, Ct)).Outcome);

        Assert.Equal(nameless, await OwnerOfAsync(Services, profileId));
        Assert.Equal(1, await TimesAuditedAsync(Services, profileId));
    }

    /// <summary>The bot's sender holds no row while Telegram answers: a message on its way goes too, and the sender goes on.</summary>
    [Fact]
    public async Task AMessageThatIsBeingSent_IsGoneToo()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, _) = await person.EnterAsync(fixture, world.Cook);
        await ForgetPerson.OkAsync(client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct));
        bool ToThem(TelegramCall call) => call.Field("chat_id") == person.TelegramId.ToString(CultureInfo.InvariantCulture);
        var answer = fixture.Factory.Telegram.Hold(world.Cook.BotId, "sendMessage", ToThem);
        await ForgetPerson.OkAsync(client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct));
        await fixture.Factory.Telegram.WaitForAsync(call => call.BotId == world.Cook.BotId && call.Method == "sendMessage" && ToThem(call));

        await EraseAsync(client);
        answer.SetResult(FakeTelegramResponse.Error(403, "Forbidden: bot was blocked by the user"));
        client.Dispose();

        // The same bot's next message leaves as always, and nothing was written for the one that is gone.
        var (next, _) = await OrderAsync(fixture, world, "Keyingi", canMessage: true);
        Assert.NotEmpty(await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, next.TelegramId));
        Assert.Empty(await PersonalDataScan.FindAsync(Services, person.Values));
    }

    private Task SpeaksRussianAsync(CustomerWorld world) => WithDbAsync(Services, db => db.Users.IgnoreQueryFilters()
        .Where(user => user.Id == world.Cook.OwnerUserId).ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, Language.Ru), Ct));

    private Task GiveAsync(Role role, long userId, CustomerWorld world) => WithDbAsync(Services, async db =>
    {
        if (role == Role.Admin)
        {
            db.AdminUsers.Add(new AdminUser { UserId = userId, Role = AdminRole.Support });
            return await db.SaveChangesAsync(Ct);
        }

        var invite = new Invite
        {
            Type = InviteType.CookHandover, Token = Guid.NewGuid().ToString("N"), CreatedBy = world.Cook.OwnerUserId, CookId = world.Cook.CookId,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(role == Role.TakingACookOver ? 1 : -1),
        };
        db.Invites.Add(invite);
        await db.SaveChangesAsync(Ct);
        db.RegistrationDrafts.Add(new RegistrationDraft
        {
            UserId = userId, Step = RegistrationStep.HandoverPhone, HandoverInviteId = invite.Id, CreatedAt = DateTimeOffset.UtcNow,
        });
        return await db.SaveChangesAsync(Ct);
    });

    private async Task<string> ConfirmedReceiptAsync(HttpClient customer, HttpClient panel, long orderId)
    {
        using var sent = await ReceiptWorld.UploadWith(customer, orderId, ReceiptWorld.Jpeg(200, 200), Guid.NewGuid());
        var receipt = await CustomerApi.ReadAsync<CustomerReceiptResponse>(Services, sent);
        await ForgetPerson.OkAsync(panel.PostAsJsonAsync($"/api/cook/orders/{orderId}/receipts/{receipt.Id}/confirm", new { }, Ct));
        return await WithDbAsync(Services, db => db.PaymentReceipts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == receipt.Id).Select(row => row.ObjectKey).SingleAsync(Ct));
    }

    private async Task StartThePlatformBotAsync(ForgetPerson person)
    {
        using var telegram = fixture.CreateClient();
        await ForgetPerson.OkAsync(TelegramUpdates.PostAsync(
            telegram, TelegramUpdates.PlatformBotId(Services), TelegramUpdates.PlatformSecret(Services),
            TelegramUpdates.Text(TelegramUpdates.User(person.TelegramId, person.Name), "/start"), Ct));
    }

    /// <summary>What a bot that could not write to them and a registration they gave up leave behind.</summary>
    private Task LeaveTracesAsync(ForgetPerson person, long userId, CustomerWorld world) => WithDbAsync(Services, async db =>
    {
        db.BotErrors.Add(new BotError
        {
            CookId = world.Cook.CookId, BotId = world.Cook.BotId, ChatId = person.TelegramId, Method = "sendMessage", ErrorCode = 403,
            Description = "Forbidden: bot was blocked by the user", CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.RegistrationDrafts.Where(draft => draft.UserId == userId).ExecuteDeleteAsync(Ct);
        db.RegistrationDrafts.Add(new RegistrationDraft
        {
            UserId = userId, Step = RegistrationStep.District, DisplayName = "Oshxona" + person.Tag, Phone = person.Phone, CreatedAt = DateTimeOffset.UtcNow,
        });
        return await db.SaveChangesAsync(Ct);
    });

    /// <summary>Everything that is counted at the cook's: their reports, the orders' money, the ledger and the platform's statistics.</summary>
    private async Task<string> SumsAsync(CustomerWorld world, HttpClient panel, params long[] otherMenus)
    {
        var parts = new List<string>();
        foreach (var granularity in new[] { "day", "week", "month" })
        {
            using var report = await panel.GetAsync($"/api/cook/reports?granularity={granularity}", Ct);
            await ForgetPerson.OkAsync(report);
            parts.Add(await report.Content.ReadAsStringAsync(Ct));
        }

        foreach (var menuId in otherMenus.Append(world.MenuId))
        {
            var menu = await CustomerApi.GetAsync<MenuOrdersResponse>(Services, panel, $"/api/cook/menus/{menuId}/orders");
            parts.AddRange(menu.Orders.Select(order => string.Create(CultureInfo.InvariantCulture,
                $"{order.Id} {order.Status} {order.Subtotal} {order.DeliveryFee} {order.Discount} {order.Total} {order.Paid} {order.PaidStatus} {order.PaymentMethod} {order.Fulfillment} {string.Join(',', order.Items.Select(item => $"{item.Name}×{item.Qty}={item.LineTotal}"))}")));
            parts.AddRange(menu.Dishes.Select(dish => $"{dish.Name} {dish.Qty}"));
        }

        parts.Add(await WithDbAsync(Services, async db =>
        {
            await CookDailyStatsView.RefreshAsync(db, Ct);
            var days = await db.CookDailyStats.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(day => day.CookId == world.Cook.CookId).OrderBy(day => day.Date).ToListAsync(Ct);
            var ledger = await db.LedgerEntries.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(entry => entry.CookId == world.Cook.CookId).OrderBy(entry => entry.Id)
                .Select(entry => new { entry.Id, entry.CookCustomerId, entry.Type, entry.Amount, entry.OrderId, entry.PaymentId, entry.CreatedAt }).ToListAsync(Ct);
            var payments = await db.Payments.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(payment => payment.CookId == world.Cook.CookId).OrderBy(payment => payment.Id)
                .Select(payment => new { payment.Id, payment.CookCustomerId, payment.Amount, payment.Method, payment.Status, payment.OrderId, payment.CreatedAt }).ToListAsync(Ct);
            return JsonSerializer.Serialize(new { days, ledger, payments });
        }));
        return string.Join('\n', parts);
    }

    private Task<List<string>> NamesAsync(params CustomerWorld[] worlds) => WithDbAsync(Services, async db =>
    {
        var ids = worlds.Select(world => world.Cook.CookId).ToList();
        return await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => ids.Contains(cook.Id))
            .OrderBy(cook => cook.DisplayName).Select(cook => cook.DisplayName).ToListAsync(Ct);
    });

    /// <summary>Rows of any table that still point at the person's own <c>users</c> row, by foreign key.</summary>
    private async Task<List<string>> RowsNamingAsync(long userId)
    {
        await using var connection = await Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        var references = new List<(string Table, string Column)>();
        await using (var keys = new NpgsqlCommand(
            """
            SELECT c.conrelid::regclass::text, a.attname
            FROM pg_constraint c
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
            WHERE c.contype = 'f' AND c.confrelid = 'users'::regclass
            """, connection))
        await using (var reader = await keys.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                references.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        Assert.Contains(("orders", "created_by"), references);
        var found = new List<string>();
        foreach (var (table, column) in references)
        {
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM {table} WHERE {column} = @id", connection);
            count.Parameters.AddWithValue("id", userId);
            if ((long)(await count.ExecuteScalarAsync(Ct))! > 0)
            {
                found.Add($"{table}.{column}");
            }
        }

        return found;
    }

    /// <summary>One row per profile, by the system for the customer, with nothing that leads back to them.</summary>
    private async Task AssertAuditedAsync(params long[] profileIds)
    {
        var ids = profileIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
        var rows = await WithDbAsync(Services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.Entity == "cook_customer" && ids.Contains(row.EntityId!)).OrderBy(row => row.Id).ToListAsync(Ct));
        var forgotten = rows.Where(row => row.Action == "customer.forgotten").ToList();
        Assert.Equal(ids.Order(StringComparer.Ordinal), forgotten.Select(row => row.EntityId!).Order(StringComparer.Ordinal));
        Assert.All(forgotten, row => Assert.Equal(
            (AuditActorType.System, null, null, "customer"),
            (row.ActorType, row.ActorUserId, row.Before, JsonNode.Parse(row.After!)!["by"]!.GetValue<string>())));

        // The merge of the phone profile told whose it became.
        var merged = Assert.Single(rows, row => row.Action == "customer.profile_merged");
        Assert.Equal((null, null), (JsonNode.Parse(merged.Before!)!["user_id"], JsonNode.Parse(merged.After!)!["user_id"]));
    }
}
