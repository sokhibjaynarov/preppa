using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Tests.Receipts;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence.Tenancy;
using static Preppa.Api.Tests.Deadlines.DeadlineWorld;

namespace Preppa.Api.Tests.Customers;

/// <summary>The customer's forget endpoints as the Mini App calls and reads them.</summary>
internal static class ForgetApi
{
    public const string Url = "/api/customer/forget";

    /// <summary>What an Uzbek cook sees afterwards.</summary>
    public const string Nameless = "O'chirilgan mijoz";

    internal sealed record Blocker(string Cook, string Kind, long? Amount = null, DateOnly? Date = null);

    internal sealed record State(List<string> Cooks, List<Blocker> Blockers);

    public static Task<State> StateAsync(IServiceProvider services, HttpClient client) => CustomerApi.GetAsync<State>(services, client, Url);

    public static Task<HttpResponseMessage> PostAsync(HttpClient client) => client.PostAsJsonAsync(Url, new { }, Ct);

    public static async Task EraseAsync(HttpClient client)
    {
        using var response = await PostAsync(client);
        await HttpAssert.StatusAsync(response, HttpStatusCode.NoContent);
    }

    /// <summary>The list of a 409 <c>forget_blocked</c>.</summary>
    public static async Task<State> BlockedAsync(IServiceProvider services, HttpResponseMessage response)
    {
        await CustomerApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "forget_blocked");
        return (await response.Content.ReadFromJsonAsync<State>(CustomerApi.Json(services), Ct))!;
    }

    public static Task<string> CookNameAsync(IServiceProvider services, CustomerWorld world) => WithDbAsync(
        services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.Id == world.Cook.CookId).Select(cook => cook.DisplayName).SingleAsync(Ct));

    /// <summary>The name, phone and <c>deleted_at</c> of the user a profile belongs to now.</summary>
    public static async Task<(long UserId, string Name, string? Phone, bool IsDeleted)> OwnerOfAsync(IServiceProvider services, long profileId)
    {
        var user = await WithDbAsync(services, db => db.CookCustomers.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(profile => profile.Id == profileId).Select(profile => profile.User).SingleAsync(Ct));
        return (user.Id, user.FirstName, user.Phone, user.DeletedAt is not null);
    }

    /// <summary>How many times a profile's data was erased.</summary>
    public static Task<int> TimesAuditedAsync(IServiceProvider services, long profileId) => WithDbAsync(
        services, db => db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(
            (AuditLogEntry row) => row.Action == "customer.forgotten" && row.EntityId == profileId.ToString(), Ct));
}
