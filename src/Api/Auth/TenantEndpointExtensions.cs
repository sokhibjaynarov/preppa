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
}
