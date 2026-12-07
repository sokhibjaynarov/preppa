using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Tests.Cooks;
using Oshpazim.Api.Tests.Customers;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Receipts;

/// <summary>Step 16, plan task 1: the cook's one card (number with Luhn, holder, optional bank) and the customer's view of it.</summary>
public sealed class CardSettingsTests(ApiPostgresFixture fixture)
{
    private static CancellationToken Ct => CookApi.Ct;

    private static object Body(string? cardNumber, string? cardHolder = "Malika Karimova", string? cardBank = null) => new
    {
        workDays = new[] { 1, 2, 3, 4, 5 },
        cardNumber,
        cardHolder,
        cardBank,
        language = "uz",
    };

    [Fact]
    public async Task Card_WithBank_IsSavedAndReadBack()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var saved = await api.PutAsync<CookSettingsResponse>("/api/cook/settings", Body("8600 0000 0000 0007", cardBank: "  Uzcard "));

        Assert.Equal(("8600000000000007", "Malika Karimova", "Uzcard"), (saved.CardNumber, saved.CardHolder, saved.CardBank));
        var read = await api.GetAsync<CookSettingsResponse>("/api/cook/settings");
        Assert.Equal("Uzcard", read.CardBank);
    }

    [Theory]
    [InlineData("8600 0000 0000 0000")] // 16 digits, fails Luhn
    [InlineData("8600 0000 0000 00")]
    [InlineData("8600-0000-0000-0007")]
    public async Task InvalidCard_Returns400CardInvalid(string number)
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PutAsJsonAsync("/api/cook/settings", Body(number), CookApi.Json, Ct);

        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "card_invalid");
    }

    [Fact]
    public async Task BankLongerThan32_Returns400()
    {
        using var api = await CookApi.CreateAsync(fixture);

        using var response = await api.Client.PutAsJsonAsync(
            "/api/cook/settings", Body("8600000000000007", cardBank: new string('b', 33)), CookApi.Json, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>A card saved before the Luhn check (an old value) does not block saving the other settings.</summary>
    [Fact]
    public async Task UnchangedOldCard_IsNotCheckedAgain()
    {
        using var api = await CookApi.CreateAsync(fixture);
        await SetDetailsAsync(api.Cook.CookId, """{"card_number": "8600000000000000", "card_holder": "Eski"}""");

        var saved = await api.PutAsync<CookSettingsResponse>("/api/cook/settings", Body("8600 0000 0000 0000", "Eski"));

        Assert.Equal("8600000000000000", saved.CardNumber);
    }

    [Fact]
    public async Task HolderAndBankWithoutNumber_AreNotKept()
    {
        using var api = await CookApi.CreateAsync(fixture);

        var saved = await api.PutAsync<CookSettingsResponse>("/api/cook/settings", Body(null, "Malika", "Uzcard"));

        Assert.Equal((null, null, null), (saved.CardNumber, saved.CardHolder, saved.CardBank));
    }

    /// <summary>The cart shows the whole card (decision 5), and no "Karta" option when the cook has none.</summary>
    [Fact]
    public async Task CustomerMe_CarriesTheCookCard()
    {
        var world = await CustomerApi.SeedWorldAsync(fixture.Services);
        await SetDetailsAsync(world.Cook.CookId, """{"card_number": "8600000000000007", "card_holder": "Malika K", "card_bank": "Uzcard"}""");
        var customer = await CustomerApi.CustomerAsync(fixture.Services, world);
        using var client = fixture.CreateClient(customer.Token);

        var me = await CustomerApi.GetAsync<CustomerMeResponse>(fixture.Services, client, "/api/customer/me");
        Assert.Equal(new PaymentCardResponse("8600000000000007", "Malika K", "Uzcard"), me.Cook.Card);

        await SetDetailsAsync(world.Cook.CookId, null);
        me = await CustomerApi.GetAsync<CustomerMeResponse>(fixture.Services, client, "/api/customer/me");
        Assert.Null(me.Cook.Card);
    }

    private async Task SetDetailsAsync(long cookId, string? details)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OshpazimDbContext>().Cooks.IgnoreQueryFilters()
            .Where(cook => cook.Id == cookId).ExecuteUpdateAsync(set => set.SetProperty(cook => cook.PaymentDetails, details), Ct);
    }
}
