using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Deadlines;
using Preppa.Api.Tests.Receipts;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Customers.ForgetApi;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>
/// The erasure and another writer at the same moment. Whichever comes first is seen by the other: an order or a merge in
/// progress is waited for and counted, and what comes after the erasure finds nobody and writes nothing.
/// </summary>
public sealed class CustomerForgetRaceTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    /// <summary>
    /// The erasure has done all but its last step, the bots' messages, and has not committed: everything else a customer's
    /// app and their bots can send comes then.
    /// </summary>
    [Fact]
    public async Task WhatIsSentWhileTheDataIsErased_LandsOnNobody()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services, deadline: DateTimeOffset.UtcNow.AddMinutes(10)); // reminders are due
        var neighbour = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, profileId) = await person.EnterAsync(fixture, world.Cook);
        await person.UseTheBotAsync(fixture, world.Cook, client);
        using var saved = await client.PostAsJsonAsync("/api/customer/addresses", person.Address(), Ct);
        var addressId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, saved)).Id;

        // The neighbour cook has them by phone, and they are about to verify that phone there.
        var byPhone = await ApiSeed.SeedPhoneCustomerAsync(Services, neighbour.Cook.CookId, person.Phone);
        var (atNeighbours, _) = await person.SignInAsync(fixture, neighbour.Cook);
        await ForgetPerson.OkAsync(atNeighbours.PostAsync("/api/customer/phone", null, Ct));
        await Outbox.DrainedAsync(Services, person.TelegramId);

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM outbox_messages WHERE chat_id = {person.TelegramId} FOR UPDATE", Ct));
        var erasing = PostAsync(client);
        await held.WaitUntilBlockingAsync(erasing);

        Task<HttpResponseMessage>[] fromTheApp =
        [
            CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(addressId, null, comment: "Izoh" + person.Tag, lines: [(world.PlovItemId, 1)])),
            client.PostAsJsonAsync("/api/customer/addresses", person.Address("Dacha"), Ct),
            client.PutAsJsonAsync($"/api/customer/addresses/{addressId}", person.Address("Hovli"), Ct),
            client.PatchAsJsonAsync("/api/customer/profile", new { firstName = person.Name, remindersEnabled = true }, Ct),
            client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct),
            client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct),
        ];
        var contact = person.ContactAsync(fixture, neighbour.Cook);
        var reminders = Services.GetRequiredService<DeadlineRemindersJob>().RunOnceAsync([world.Cook.CookId], Ct);
        await held.WaitUntilAllWaitAsync([erasing, .. fromTheApp, contact, reminders]);
        await held.CommitAsync();

        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        foreach (var request in fromTheApp)
        {
            using var response = await request;
            Assert.True(
                response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Conflict,
                $"{response.RequestMessage!.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        await ForgetPerson.OkAsync(contact); // Telegram is told that the update was taken
        await reminders;
        client.Dispose();
        atNeighbours.Dispose();

        Assert.True((await OwnerOfAsync(Services, profileId)).IsDeleted);
        Assert.Equal(0, await CustomerApi.SoldAsync(Services, world.PlovItemId));
        Assert.Equal((byPhone.UserId, "Bahrom aka", person.Phone, false), await OwnerOfAsync(Services, byPhone.CookCustomerId));
        Assert.Empty(await PersonalDataScan.FindAsync(
            Services, person.Values, new Dictionary<string, string> { ["users"] = $"id = {byPhone.UserId}" })); // the neighbour's own record
    }

    /// <summary>
    /// The same moment for somebody whose own row stays (a cook's owner, an admin): "is the person still here" is true for
    /// them before and after, so what their app read before the erasure must not be written after it.
    /// </summary>
    [Fact]
    public async Task WhatSomebodyWithAnotherRoleSendsMeanwhile_LandsOnNobodyEither()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, userId, profileId) = await person.EnterAsync(fixture, world.Cook);
        await WithDbAsync(Services, db =>
        {
            db.AdminUsers.Add(new AdminUser { UserId = userId, Role = AdminRole.Support });
            return db.SaveChangesAsync(Ct);
        });
        await person.UseTheBotAsync(fixture, world.Cook, client);
        var requestId = Guid.NewGuid();
        using var saved = await client.PostAsJsonAsync("/api/customer/addresses", person.Address(requestId: requestId), Ct);
        var addressId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, saved)).Id;
        await Outbox.DrainedAsync(Services, person.TelegramId);

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM outbox_messages WHERE chat_id = {person.TelegramId} FOR UPDATE", Ct));
        var erasing = PostAsync(client);
        await held.WaitUntilBlockingAsync(erasing);

        (Task<HttpResponseMessage> Request, string Answer)[] sent =
        [
            (client.PutAsJsonAsync($"/api/customer/addresses/{addressId}", person.Address("Hovli"), Ct), "401 session_ended"),
            (client.PostAsJsonAsync("/api/customer/addresses", person.Address("Dacha", requestId), Ct), "401 session_ended"),
            (client.PostAsJsonAsync("/api/customer/addresses", person.Address("Ish"), Ct), "401 session_ended"),
            (client.PostAsJsonAsync("/api/customer/location-request", new { }, Ct), "401 session_ended"),
            (client.PatchAsJsonAsync("/api/customer/profile", new { firstName = "Yangi" + person.Tag, remindersEnabled = true }, Ct), "409 profile_required"),
            (client.PostAsJsonAsync("/api/customer/write-access", new { }, Ct), "409 profile_required"),
        ];
        await held.WaitUntilAllWaitAsync([erasing, .. sent.Select(one => one.Request)]);
        await held.CommitAsync();

        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        var answers = new List<string>();
        foreach (var (request, _) in sent)
        {
            using var response = await request;
            answers.Add($"{(int)response.StatusCode} {await CustomerApi.CodeAsync(response)}");
        }

        Assert.Equal(string.Join(", ", sent.Select(one => one.Answer)), string.Join(", ", answers));
        client.Dispose();
        Assert.True((await OwnerOfAsync(Services, profileId)).IsDeleted);
        Assert.Empty(await PersonalDataScan.FindAsync(
            Services, person.Values, new Dictionary<string, string> { ["users"] = $"id = {userId}" })); // they are still an admin
        Assert.Equal(person.Name, await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.Id == userId).Select(user => user.FirstName).SingleAsync(Ct)));
    }

    /// <summary>
    /// An order of yesterday that nobody marked does not hold the erasure back. Whoever marks it in that moment waits for the
    /// erasure, and then there is nobody to write to.
    /// </summary>
    [Theory]
    [InlineData("delivery")]
    [InlineData("pickup")]
    public async Task AnOldOrderMarkedMeanwhile_TellsNobody(string fulfillment)
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        await CustomerApi.SetTermsAsync(Services, world.Cook.CookId, terms => { terms.PickupEnabled = true; terms.PickupText = "Amir Temur 12"; });
        var (client, _, profileId) = await person.EnterAsync(fixture, world.Cook);
        await person.UseTheBotAsync(fixture, world.Cook, client);
        using var panel = CookClient(fixture, world.Cook);
        var (menuId, itemId) = await ForgetPerson.YesterdaysMenuAsync(Services, world);
        using var placed = await panel.PostAsJsonAsync($"/api/cook/menus/{menuId}/orders", new
        {
            clientRequestId = Guid.NewGuid(),
            cookCustomerId = profileId,
            addressId = fulfillment == "delivery" ? world.AddressId : (long?)null,
            fulfillment,
            items = new[] { new { menuItemId = itemId, qty = 1 } },
            paymentMethod = "cash",
        }, Ct);
        var order = (await CustomerApi.ReadAsync<PlacedOrderResponse>(Services, placed)).Order;
        await person.PayAsync(panel, profileId, order.Total);
        using var courier = fulfillment == "delivery" ? await ForgetPerson.CourierAsync(fixture, world, menuId, world.AddressId) : null;
        await Outbox.DrainedAsync(Services, person.TelegramId);

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM outbox_messages WHERE chat_id = {person.TelegramId} FOR UPDATE", Ct));
        var erasing = PostAsync(client);
        await held.WaitUntilBlockingAsync(erasing);
        var marking = courier is null
            ? panel.PostAsJsonAsync($"/api/cook/orders/{order.Id}/ready", new { }, Ct)
            : courier.PostAsJsonAsync("/api/courier/deliver", new { orderIds = new[] { order.Id } }, Ct);
        await held.WaitUntilAllWaitAsync(erasing, marking);
        await held.CommitAsync();

        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        await ForgetPerson.OkAsync(marking);
        Assert.Equal(0, await WithDbAsync(Services, db => db.OutboxMessages.CountAsync(message => message.ChatId == person.TelegramId, Ct)));
        client.Dispose();
    }

    /// <summary>The order has begun and waits for its portions: the erasure waits for the order, sees it and stops.</summary>
    [Fact]
    public async Task AnOrderBeingPlaced_IsSeen()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, profileId) = await person.EnterAsync(fixture, world.Cook);
        using var saved = await client.PostAsJsonAsync("/api/customer/addresses", person.Address(), Ct);
        var addressId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, saved)).Id;

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM daily_menu_items WHERE id = {world.PlovItemId} FOR UPDATE", Ct));
        var placing = CustomerApi.PlaceAsync(client, world.MenuId, CustomerApi.OrderBodyTo(addressId, null, lines: [(world.PlovItemId, 1)]));
        await held.WaitUntilBlockingAsync(placing);
        var erasing = PostAsync(client);
        await held.WaitUntilAllWaitAsync(placing, erasing);
        await held.CommitAsync();

        using var placed = await placing;
        await HttpAssert.StatusAsync(placed, HttpStatusCode.Created);
        using var refused = await erasing;
        var blocked = await BlockedAsync(Services, refused);
        Assert.Equal([new Blocker(await CookNameAsync(Services, world), "order", Date: TashkentTime.Today(DateTimeOffset.UtcNow))], blocked.Blockers);
        Assert.False((await OwnerOfAsync(Services, profileId)).IsDeleted);
        client.Dispose();
    }

    /// <summary>An address is being written: the erasure waits for it and takes it too.</summary>
    [Fact]
    public async Task AnAddressBeingSaved_IsErasedToo()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, profileId) = await person.EnterAsync(fixture, world.Cook);
        using var first = await client.PostAsJsonAsync("/api/customer/addresses", person.Address(), Ct);
        var addressId = (await CustomerApi.ReadAsync<CustomerAddressResponse>(Services, first)).Id;

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM addresses WHERE id = {addressId} FOR UPDATE", Ct));
        var saving = client.PutAsJsonAsync($"/api/customer/addresses/{addressId}", person.Address("Hovli"), Ct);
        await held.WaitUntilBlockingAsync(saving);
        var erasing = PostAsync(client);
        await held.WaitUntilAllWaitAsync(saving, erasing);
        await held.CommitAsync();

        using var saved = await saving;
        await HttpAssert.StatusAsync(saved, HttpStatusCode.OK);
        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        client.Dispose();
        Assert.True((await OwnerOfAsync(Services, profileId)).IsDeleted);
        Assert.Empty(await PersonalDataScan.FindAsync(Services, person.Values));
    }

    /// <summary>
    /// The phone is being merged at another cook: the erasure began without that profile, and takes it too once it is theirs.
    /// </summary>
    [Fact]
    public async Task AProfileBeingMerged_IsErasedToo()
    {
        var person = ForgetPerson.New();
        var world = await CustomerApi.SeedWorldAsync(Services);
        var neighbour = await CustomerApi.SeedWorldAsync(Services);
        var (client, _, profileId) = await person.EnterAsync(fixture, world.Cook);
        using var panel = CookClient(fixture, neighbour.Cook);
        var byPhone = await person.OrderByPhoneYesterdayAsync(Services, neighbour, panel);
        var (atNeighbours, _) = await person.SignInAsync(fixture, neighbour.Cook);
        await ForgetPerson.OkAsync(atNeighbours.PostAsync("/api/customer/phone", null, Ct));

        await using var held = await HeldTransaction.BeginAsync(Services, db => db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM cook_customers WHERE id = {byPhone.ProfileId} FOR UPDATE", Ct));
        var contact = person.ContactAsync(fixture, neighbour.Cook);
        await held.WaitUntilBlockingAsync(contact);
        var erasing = PostAsync(client);
        await held.WaitUntilAllWaitAsync(contact, erasing);
        await held.CommitAsync();

        await ForgetPerson.OkAsync(contact);
        using var erased = await erasing;
        await HttpAssert.StatusAsync(erased, HttpStatusCode.NoContent);
        Assert.Equal((Nameless, true), ((await OwnerOfAsync(Services, profileId)).Name, (await OwnerOfAsync(Services, profileId)).IsDeleted));
        Assert.Equal((Nameless, true), ((await OwnerOfAsync(Services, byPhone.ProfileId)).Name, (await OwnerOfAsync(Services, byPhone.ProfileId)).IsDeleted));
        Assert.Empty(await PersonalDataScan.FindAsync(
            Services, person.Values, new Dictionary<string, string> { ["outbox_messages"] = $"chat_id = {neighbour.Cook.OwnerTelegramId} AND alert_key IS NULL" }));
        client.Dispose();
        atNeighbours.Dispose();
    }
}
