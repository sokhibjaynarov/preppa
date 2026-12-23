using Preppa.Api.Auth;
using Preppa.Api.Cooks;

namespace Preppa.Api.Admin;

/// <summary>
/// Admin panel cooks (SPEC "Super-admin panel" 2–3: list, "Umumiy" and "Faollik"). Reads for owner and support
/// (support sees phones masked); edits for the owner only, each with an <c>audit_log</c> row (before and after).
/// Admin code has no tenant: cook tables are read with the filter ignored on purpose.
/// The handlers are in <see cref="AdminCookList"/>, <see cref="AdminCookCard"/>, <see cref="AdminCookCreation"/> and
/// <see cref="AdminCookEdits"/>.
/// </summary>
public static class AdminCookEndpoints
{
    public static IEndpointRouteBuilder MapAdminCookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);
        group.MapGet("cooks", AdminCookList.ListAsync);
        group.MapGet("cooks.csv", AdminCookList.CsvAsync);
        group.MapGet("cooks/{id:long}", AdminCookCard.GetAsync);
        group.MapGet("cooks/{id:long}/activity", AdminCookCard.ActivityAsync);
        group.MapPut("cooks/{id:long}", AdminCookEdits.UpdateAsync).RequireAuthorization(Policies.Owner);
        group.MapPost("cooks/{id:long}/extend-trial", AdminCookEdits.ExtendTrialAsync).RequireAuthorization(Policies.Owner);
        group.MapPost("cooks", AdminCookCreation.CreateAsync).RequireAuthorization(Policies.Owner).AsPhotoUpload();
        return endpoints;
    }
}
