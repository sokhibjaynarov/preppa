using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Users;

namespace Oshpazim.Api.Tests.Isolation;

/// <summary>SPEC acceptance: a cook's token asking for another cook's menu, order or customer gets 404.</summary>
public sealed class CookIsolationTests(ApiPostgresFixture fixture)
{
    public enum Resource
    {
        Menu,
        Order,
        Customer,
    }

    private static string Path(Resource resource, SeededCookData data) => resource switch
    {
        Resource.Menu => $"/api/cook/menus/{data.MenuId}",
        Resource.Order => $"/api/cook/orders/{data.OrderId}",
        Resource.Customer => $"/api/cook/customers/{data.CookCustomerId}",
        _ => throw new ArgumentOutOfRangeException(nameof(resource)),
    };

    private string MiniAppToken(SeededCook cook, params string[] roles) => fixture.Services.GetRequiredService<JwtIssuer>()
        .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, roles).Token;

    [Theory]
    [InlineData(Resource.Menu)]
    [InlineData(Resource.Order)]
    [InlineData(Resource.Customer)]
    public async Task CookAToken_RequestingCookBRow_Returns404(Resource resource)
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var cookB = await ApiSeed.SeedCookAsync(fixture.Services);
        var dataB = await ApiSeed.SeedCookDataAsync(fixture.Services, cookB.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cookA, Roles.Customer, Roles.Cook));
        var response = await client.GetAsync(Path(resource, dataB), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Resource.Menu)]
    [InlineData(Resource.Order)]
    [InlineData(Resource.Customer)]
    public async Task CookAToken_RequestingOwnRow_Returns200(Resource resource)
    {
        var cookA = await ApiSeed.SeedCookAsync(fixture.Services);
        var dataA = await ApiSeed.SeedCookDataAsync(fixture.Services, cookA.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cookA, Roles.Customer, Roles.Cook));
        var response = await client.GetAsync(Path(resource, dataA), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CustomerToken_OnCookEndpoint_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var data = await ApiSeed.SeedCookDataAsync(fixture.Services, cook.CookId);

        using var client = fixture.CreateClient(MiniAppToken(cook, Roles.Customer));
        var response = await client.GetAsync(Path(Resource.Menu, data), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminToken_OnCookEndpoint_Returns403()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var data = await ApiSeed.SeedCookDataAsync(fixture.Services, cook.CookId);
        var admin = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        var token = fixture.Services.GetRequiredService<JwtIssuer>().IssueAdmin(admin.UserId, admin.TelegramId, Roles.Owner).Token;

        using var client = fixture.CreateClient(token);
        var response = await client.GetAsync(Path(Resource.Menu, data), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
