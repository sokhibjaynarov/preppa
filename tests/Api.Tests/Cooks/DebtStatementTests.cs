using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Debts;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Api.Tests.Telegram;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Deadlines.DeadlineWorld;

namespace Oshpazim.Api.Tests.Cooks;

/// <summary>
/// "Hisob-kitob yuborish" (step 10): the statement text (total debt, unpaid orders with what is left, the card),
/// shown for copying and sent once per request through the cook's bot.
/// </summary>
public sealed class DebtStatementTests(ApiPostgresFixture fixture)
{
    private const string Card = "8600 1234 5678 9012";

    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Get_TextWithTotalUnpaidRemainderAndCard_ForCopying()
    {
        var world = await WorldAsync();
        var (customer, _) = await OrderAsync(fixture, world, "Dilnoza");
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        using (var pay = await cook.PostAsJsonAsync(
                   $"/api/cook/customers/{customer.ProfileId}/payments", new { clientRequestId = Guid.NewGuid(), amount = 10_000, method = "cash" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, pay.StatusCode);
        }

        var statement = await CustomerApi.GetAsync<DebtStatementResponse>(Services, cook, $"/api/cook/customers/{customer.ProfileId}/statement");

        Assert.Equal(
            $"Cook {world.Cook.BotId}: hisob-kitob.\nJami qarz: 25 000 so'm.\n{Today(world, Services)} — 25 000 so'm\n\nTo'lov uchun: {Card} (Malika)",
            statement.Text);
        Assert.Equal(25_000, statement.Debt);
        Assert.False(statement.CanMessage);
    }

    [Fact]
    public async Task Post_SendsOncePerRequest_InTheCustomersLanguage()
    {
        var world = await WorldAsync();
        var (customer, _) = await OrderAsync(fixture, world, "Ivan", canMessage: true);
        await WithDbAsync(Services, db => db.Users.IgnoreQueryFilters().Where(user => user.Id == customer.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, Language.Ru), Ct));
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);
        var path = $"/api/cook/customers/{customer.ProfileId}/statement";
        var id = Guid.NewGuid();

        using (var first = await cook.PostAsJsonAsync(path, new { clientRequestId = id }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.False((await CustomerApi.ReadAsync<DebtStatementSent>(Services, first)).Repeated);
        }

        using (var repeat = await cook.PostAsJsonAsync(path, new { clientRequestId = id }, Ct))
        {
            Assert.True((await CustomerApi.ReadAsync<DebtStatementSent>(Services, repeat)).Repeated);
        }

        var sent = await StatementsAsync(world, customer.TelegramId);
        var text = Assert.Single(sent);
        Assert.StartsWith($"Cook {world.Cook.BotId}: расчёт.\nОбщий долг: 35 000 сум.", text);

        using (var again = await cook.PostAsJsonAsync(path, new { clientRequestId = Guid.NewGuid() }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal(2, (await StatementsAsync(world, customer.TelegramId)).Count);
    }

    /// <summary>Step 15 (D4): turning the weekly reminder off does not stop the statement the cook sends by hand.</summary>
    [Fact]
    public async Task Post_ReachesACustomerWhoTurnedTheWeeklyReminderOff()
    {
        var world = await WorldAsync();
        var (customer, _) = await OrderAsync(fixture, world, "Dilnoza", canMessage: true);
        using (var client = fixture.CreateClient(customer.Token))
        using (var off = await client.PatchAsJsonAsync("/api/customer/profile", new { debtRemindersEnabled = false }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            Assert.False(JsonNode.Parse(await off.Content.ReadAsStringAsync(Ct))?["profile"]?["debtRemindersEnabled"]?.GetValue<bool>() ?? true);
        }

        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        using (var sent = await cook.PostAsJsonAsync($"/api/cook/customers/{customer.ProfileId}/statement", new { clientRequestId = Guid.NewGuid() }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        Assert.StartsWith($"Cook {world.Cook.BotId}: hisob-kitob.\nJami qarz: 35 000 so'm.", Assert.Single(await StatementsAsync(world, customer.TelegramId)));
    }

    [Fact]
    public async Task Post_CannotMessage_NoDebt_BadRequest()
    {
        var world = await WorldAsync();
        var (silent, _) = await OrderAsync(fixture, world, "Bobur", canMessage: false);
        var clean = await CustomerApi.CustomerAsync(Services, world, firstName: "Anvar", canMessage: true);
        await CloseMenuAsync(Services, world);
        using var cook = CookClient(fixture, world.Cook);

        using (var blocked = await cook.PostAsJsonAsync($"/api/cook/customers/{silent.ProfileId}/statement", new { clientRequestId = Guid.NewGuid() }, Ct))
        {
            await CustomerApi.AssertProblemAsync(blocked, HttpStatusCode.Conflict, "customer_cannot_be_messaged");
        }

        using (var nothing = await cook.PostAsJsonAsync($"/api/cook/customers/{clean.ProfileId}/statement", new { clientRequestId = Guid.NewGuid() }, Ct))
        {
            await CustomerApi.AssertProblemAsync(nothing, HttpStatusCode.Conflict, "customer_has_no_debt");
        }

        using (var empty = await cook.PostAsJsonAsync($"/api/cook/customers/{silent.ProfileId}/statement", new { clientRequestId = Guid.Empty }, Ct))
        {
            await CustomerApi.AssertProblemAsync(empty, HttpStatusCode.BadRequest, "statement_invalid");
        }

        Assert.Empty(await StatementsAsync(world, silent.TelegramId));
        Assert.Equal(0, await WithDbAsync(Services, db => db.DebtNotices.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(notice => notice.CookId == world.Cook.CookId, Ct)));
    }

    [Fact]
    public async Task Text_AtMostFifteenLines_ThenVaYana_AndNeverOverTelegramsLimit()
    {
        var world = await WorldAsync();
        await using var scope = Services.CreateAsyncScope();
        var messages = scope.ServiceProvider.GetRequiredService<DebtMessages>();
        var lines = Enumerable.Range(1, 17).Select(day => new DebtLine(new DateOnly(2026, 11, day), 10_000)).ToList();

        var text = await messages.StatementAsync(world.Cook.CookId, "Malika opa", $$"""{"card_number":"{{Card}}"}""", 170_000, lines, Language.Uz, Ct);

        Assert.Contains("01.11.2026 — 10 000 so'm\n", text);
        Assert.Contains("15.11.2026 — 10 000 so'm\nva yana 2 ta buyurtma\n\nTo'lov uchun: " + Card, text);
        Assert.DoesNotContain("16.11.2026", text);

        var huge = await messages.StatementAsync(world.Cook.CookId, new string('M', 5_000), null, 170_000, lines, Language.Uz, Ct);
        Assert.True(huge.Length <= DebtMessages.TelegramLimit, $"{huge.Length} characters.");
    }

    private async Task<CustomerWorld> WorldAsync()
    {
        var world = await CustomerApi.SeedWorldAsync(Services, plovLimit: null);
        await WithDbAsync(Services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == world.Cook.CookId)
            .ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PaymentDetails, $$"""{"card_number":"{{Card}}","card_holder":"Malika"}"""), Ct));
        return world;
    }

    private async Task<List<string>> StatementsAsync(CustomerWorld world, long chatId) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, world.Cook.BotId, chatId)).Select(call => call.Field("text") ?? "")
            .Where(text => text.Contains("hisob-kitob", StringComparison.Ordinal) || text.Contains("расчёт", StringComparison.Ordinal))];
}
