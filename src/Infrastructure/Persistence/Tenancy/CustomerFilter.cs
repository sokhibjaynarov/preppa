namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>
/// The named query filter that, in a customer's own Mini App session (<see cref="CookTenant.SetCustomer"/>), narrows
/// the cook's rows to that customer's: their profiles (<c>cook_customers</c>), orders, order lines, ledger entries and
/// payments. The tenant filter alone would show the customer every order of the cook. Outside a customer session
/// (cook panel, platform code, jobs) it lets everything through.
/// Only aggregate counts that are public by design (an address's order count for its bonus progress) bypass it, with
/// <c>IgnoreQueryFilters([CustomerFilter.Name])</c>, and never return rows.
/// </summary>
public static class CustomerFilter
{
    public const string Name = "Customer";
}
