using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Auth;

/// <summary>Endpoint groups that set the request's tenant before any handler touches the database.</summary>
public static class TenantEndpointExtensions
{
    /// <summary>
    /// Cook panel actions an admin acting as the cook may never take, even in a writing session (step 14 plan
    /// decision 3), as "METHOD route template": the location fallback (its bot message goes to the cook's chat, not the
    /// admin's), the debt statement message (writing to a customer in the cook's name) and the cook's <c>g_</c>
    /// group-attach link, read or rotated (either hands out the token that links a group to the cook), a phone
    /// customer's personal address, created, edited or deactivated (the admin never sees it: <see cref="CookViewer"/>, so
    /// must not write it either), and step 13's courier link, made ("O'zim yetkazaman" too) or revoked: its token opens
    /// the personal stops and phones to whoever holds it (the courier list shows an impersonating admin no URL either),
    /// and step 16's card receipt image (personal financial data: only the cook and the customer see it).
    /// "Mijoz ko'rinishi" is refused by its own endpoint (<c>POST /api/auth/miniapp/preview</c>), outside the cook groups.
    /// </summary>
    public static IReadOnlySet<string> ImpersonationForbidden { get; } = new[]
    {
        "GET /api/cook/group-link/",
        "POST /api/cook/group-link/rotate",
        "GET /api/cook/location-request",
        "POST /api/cook/location-request",
        "POST /api/cook/customers/{id:long}/statement",
        "POST /api/cook/customers/{id:long}/addresses",
        "PUT /api/cook/customers/{id:long}/addresses/{addressId:long}",
        "POST /api/cook/customers/{id:long}/addresses/{addressId:long}/deactivate",
        "POST /api/cook/menus/{id:long}/courier-links",
        "POST /api/cook/courier-links/{id:long}/revoke",
        "GET /api/cook/orders/{id:long}/receipts/{receiptId:long}/image",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Cook panel endpoints: policy <see cref="Policies.Cook"/>, and the scope's tenant is the token's cook.
    /// Handlers use plain queries, so another cook's rows are simply not found. Panel use counts as the cook's activity
    /// (<see cref="Cooks.CookActivityTracker"/>, at most once per 5 minutes).
    /// An admin acting as the cook (<see cref="AuthClaims.Impersonation"/>) passes one gate first: the
    /// <see cref="ImpersonationForbidden"/> actions get 403 <c>impersonation_not_allowed</c>, a read-only session's
    /// non-reads 403 <c>impersonation_read_only</c>; a writing session's successful write is audited
    /// (<c>impersonation.write</c>), and none of it counts as the cook's activity.
    /// </summary>
    public static RouteGroupBuilder RequireCookTenant(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(Policies.Cook);
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var services = http.RequestServices;
            var cookId = http.User.GetCookId();
            var impersonation = http.User.GetImpersonation();
            if (impersonation is null)
            {
                services.GetRequiredService<CookTenant>().SetCook(cookId);
                await services.GetRequiredService<Cooks.CookActivityTracker>().TouchAsync(
                    services.GetRequiredService<OshpazimDbContext>(), cookId, http.RequestAborted);
                return await next(context);
            }

            var method = HttpMethods.GetCanonicalizedValue(http.Request.Method);
            var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (route is null || ImpersonationForbidden.Contains($"{method} {route}"))
            {
                return Cooks.CookProblems.Problem(
                    StatusCodes.Status403Forbidden, "impersonation_not_allowed", "Not allowed while acting as the cook.");
            }

            var reads = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
            if (!reads && !impersonation.CanWrite)
            {
                return Cooks.CookProblems.Problem(
                    StatusCodes.Status403Forbidden, "impersonation_read_only", "This session may only read.");
            }

            // Resolved before the endpoint runs: a write whose session cannot be audited fails before it changes anything.
            var actor = reads ? null : http.GetAuditActor();
            services.GetRequiredService<CookTenant>().SetCook(cookId);
            var result = await next(context);
            if (actor is not null && StatusOf(result, http) is >= 200 and < 300 and var status)
            {
                await TryAuditWriteAsync(services, actor, cookId, $"{method} {route}", http.Request.RouteValues["id"], status);
            }

            return result;
        });

        return group;
    }

    /// <summary>
    /// Customer endpoints in a cook's Mini App: policy <see cref="Policies.Customer"/>, and the scope's tenant is the
    /// token's cook with the token's user acting in their own session. The cook's read-only "customer view" session
    /// (<see cref="AuthClaims.Preview"/>) may only read: any other method gets 403 <c>cook_preview</c>, whatever the
    /// endpoint and whether or not the cook has a profile.
    /// </summary>
    public static RouteGroupBuilder RequireCustomerTenant(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(Policies.Customer);
        group.AddEndpointFilter(async (context, next) =>
        {
            var user = context.HttpContext.User;
            var method = context.HttpContext.Request.Method;
            if (user.IsPreview() && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
            {
                return Cooks.CookProblems.Problem(StatusCodes.Status403Forbidden, "cook_preview", "The cook's customer view is read-only.");
            }

            var tenant = context.HttpContext.RequestServices.GetRequiredService<CookTenant>();
            tenant.SetCustomer(user.GetCookId(), user.GetUserId());
            return await next(context);
        });

        return group;
    }

    /// <summary>
    /// The status code the endpoint's result will be written with. A plain value is written as 200; a result that does
    /// not tell its status counts as the response's current one (200 unless the handler set it), so a write is audited
    /// rather than missed.
    /// </summary>
    private static int StatusOf(object? result, HttpContext http)
    {
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        return result switch
        {
            IStatusCodeHttpResult { StatusCode: int status } => status,
            IResult => http.Response.StatusCode,
            _ => StatusCodes.Status200OK,
        };
    }

    /// <summary>
    /// The handlers commit their own transactions, so the audit row cannot join them; it follows the commit. If it
    /// fails, the change has still happened: the answer stays the handler's (a 500 would invite a repeat of a
    /// non-idempotent write) and the miss is logged at Error level for the owner to see.
    /// </summary>
    private static async Task TryAuditWriteAsync(
        IServiceProvider services, AuditActor actor, long cookId, string route, object? id, int status)
    {
        try
        {
            await AuditWriteAsync(services, actor, cookId, route, id, status);
        }
        catch (Exception exception) when (exception is DbUpdateException or Npgsql.NpgsqlException or InvalidOperationException or TimeoutException)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TenantEndpointExtensions)).LogError(
                "impersonation.write audit not saved: session {SessionId}, cook {CookId}, {Route} ({Status}): {ErrorType}.",
                actor.SessionId, cookId, route, status, exception.GetType().Name);
        }
    }

    /// <summary>
    /// <c>impersonation.write</c> after the endpoint has saved (and committed) its change, with the session's reason and
    /// id. Its own scope and database context, so nothing the handler left tracked is saved with it, and no cancellation:
    /// a write the client stopped waiting for has still happened.
    /// </summary>
    private static async Task AuditWriteAsync(
        IServiceProvider services, AuditActor actor, long cookId, string route, object? id, int status)
    {
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = actor.Type,
            ActorUserId = actor.UserId,
            CookId = cookId,
            ImpersonatingCookId = actor.ImpersonatingCookId,
            Reason = actor.Reason,
            Action = "impersonation.write",
            Entity = route,
            EntityId = id is null ? null : Convert.ToString(id, CultureInfo.InvariantCulture),
            After = new JsonObject { ["status"] = status, ["session_id"] = actor.SessionId }.ToJsonString(),
            CreatedAt = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow(),
        });
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
