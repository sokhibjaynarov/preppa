using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Billing.BillingSeed;
using static Oshpazim.Api.Tests.Owner.StatsSeed;
using Ct2 = Oshpazim.Api.Tests.Billing.BillingSeed;

namespace Oshpazim.Api.Tests.Billing;

/// <summary>
/// SPEC "Super-admin panel" permissions: "Billing, bloklash, xabarnoma — faqat owner" (plan decision 16, Task 9): every
/// billing route is owner only (support 403, no token 401, a Mini App token 403), a new billing route without the
/// owner policy fails the meta test, support's cook card carries no billing detail, and no cook or customer route
/// serves invoices (decision 15).
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class BillingAuthorizationTests(ApiPostgresFixture fixture)
{
    /// <summary>The plan list stays readable for support: the cook list filters and the cook edit form use it (Task 3).</summary>
    private const string PlansList = "GET /api/admin/plans";

    private static CancellationToken Ct => Ct2.Ct;

    private IReadOnlyList<(string Method, string Route, IReadOnlyList<string> Policies)> BillingRoutes() =>
        [.. fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText is { } raw
                && (raw.StartsWith("/api/admin/invoices", StringComparison.Ordinal)
                    || raw.StartsWith("/api/admin/billing", StringComparison.Ordinal)
                    || raw.StartsWith("/api/admin/plans", StringComparison.Ordinal)))
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(method => (
                method,
                endpoint.RoutePattern.RawText!,
                (IReadOnlyList<string>)[.. endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy ?? "")])))];

    [Fact]
    public void EveryBillingRoute_RequiresTheOwnerPolicy()
    {
        var routes = BillingRoutes();
        Assert.True(routes.Count >= 9, string.Join(", ", routes.Select(route => route.Route)));
        foreach (var (method, route, policies) in routes)
        {
            if ($"{method} {route}" == PlansList)
            {
                Assert.Contains(Policies.Admin, policies);
                continue;
            }

            Assert.True(policies.Contains(Policies.Owner), $"{method} {route} is not owner only: {string.Join(", ", policies)}");
        }
    }

    [Fact]
    public void NoCookOrCustomerRoute_ServesInvoicesOrBilling()
    {
        var leaks = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? "")
            .Where(raw => !raw.StartsWith("/api/admin", StringComparison.Ordinal)
                && (raw.Contains("invoice", StringComparison.OrdinalIgnoreCase) || raw.Contains("billing", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Assert.Empty(leaks);
    }

    [Fact]
    public async Task SupportNoTokenAndMiniApp_AreRefusedOnEveryOwnerBillingRoute()
    {
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        var invoiceId = await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);
        using var support = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Support));
        using var anonymous = fixture.CreateClient();
        using var miniApp = fixture.CreateClient(fixture.Services.GetRequiredService<JwtIssuer>()
            .IssueMiniApp(cook.OwnerUserId, cook.OwnerTelegramId, cook.CookId, cook.BotId, [Roles.Customer, Roles.Cook]).Token);
        using var owner = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Owner));

        foreach (var (method, route, _) in BillingRoutes().Where(route => $"{route.Method} {route.Route}" != PlansList))
        {
            var path = route.Replace("{id:long}", invoiceId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            foreach (var (client, expected) in new[] { (support, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized), (miniApp, HttpStatusCode.Forbidden) })
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
                using var response = await client.SendAsync(request, Ct);
                Assert.True(expected == response.StatusCode, $"{method} {path}: {(int)response.StatusCode}, expected {(int)expected}");
            }

            if (method == "GET")
            {
                using var response = await owner.GetAsync(path, Ct);
                Assert.True(response.IsSuccessStatusCode, $"owner GET {path}: {(int)response.StatusCode}");
            }
        }

        // Nothing changed on the invoice.
        var invoice = Assert.Single(await InvoicesAsync(fixture.Services, cook.CookId));
        Assert.Equal(Domain.Finance.InvoiceStatus.Pending, invoice.Status);
    }

    [Fact]
    public async Task SupportCookCard_CarriesNoBillingDetail()
    {
        await CardAsync(fixture.Services);
        var cook = await ApiSeed.SeedCookAsync(fixture.Services);
        await ApiSeed.SeedInvoiceAsync(fixture.Services, cook.CookId);
        using var support = fixture.CreateClient(await AdminTokenAsync(fixture.Services, AdminRole.Support));

        foreach (var path in new[] { $"/api/admin/cooks/{cook.CookId}", $"/api/admin/cooks/{cook.CookId}/activity", "/api/admin/cooks", "/api/admin/dashboard" })
        {
            using var response = await support.GetAsync(path, Ct);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode}");
            Assert.DoesNotContain("invoices", body, StringComparison.OrdinalIgnoreCase);
            // The whole card in either form: a bare "8600" also matches timestamp fractions such as ".586007".
            Assert.DoesNotContain("8600 0000", body, StringComparison.Ordinal);
            Assert.DoesNotContain("86000000", body, StringComparison.Ordinal);
            Assert.DoesNotContain("cardNumber", body, StringComparison.OrdinalIgnoreCase);
        }
    }
}
