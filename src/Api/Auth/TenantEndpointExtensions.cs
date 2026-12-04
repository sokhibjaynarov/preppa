using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Auth;

/// <summary>Endpoint groups that set the request's tenant before any handler touches the database.</summary>
public static class TenantEndpointExtensions
{
    /// <summary>
    /// Cook panel endpoints: policy <see cref="Policies.Cook"/>, and the scope's tenant is the token's cook.
    /// Handlers use plain queries, so another cook's rows are simply not found.
    /// </summary>
    public static RouteGroupBuilder RequireCookTenant(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(Policies.Cook);
        group.AddEndpointFilter(async (context, next) =>
        {
            var tenant = context.HttpContext.RequestServices.GetRequiredService<CookTenant>();
            tenant.SetCook(context.HttpContext.User.GetCookId());
            return await next(context);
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
}
