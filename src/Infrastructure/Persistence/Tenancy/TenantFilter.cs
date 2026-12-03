namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>
/// The named query filter that scopes rows to the current cook. Platform code (webhooks, login, jobs,
/// admin) that must see across cooks bypasses it explicitly with
/// <c>IgnoreQueryFilters([TenantFilter.Name])</c>.
/// </summary>
public static class TenantFilter
{
    public const string Name = "Tenant";
}
