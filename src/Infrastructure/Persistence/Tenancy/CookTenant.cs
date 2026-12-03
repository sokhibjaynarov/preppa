namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>
/// Scoped tenant holder. Authentication (or a job, per cook) sets it once per scope;
/// switching to another cook or actor inside the same scope is a bug and throws.
/// </summary>
public sealed class CookTenant : ICookTenant
{
    public long? CookId { get; private set; }

    public long? CustomerUserId { get; private set; }

    /// <summary>The cook acts (cook panel, or an admin acting as the cook).</summary>
    public void SetCook(long cookId) => Set(cookId, customerUserId: null);

    /// <summary>A customer acts through the cook's Mini App in their own session.</summary>
    public void SetCustomer(long cookId, long userId) => Set(cookId, userId);

    private void Set(long cookId, long? customerUserId)
    {
        if (CookId is long current && (current != cookId || CustomerUserId != customerUserId))
        {
            throw new InvalidOperationException(
                $"The scope already belongs to cook {current} (customer {CustomerUserId?.ToString() ?? "none"}) "
                + $"and cannot switch to cook {cookId} (customer {customerUserId?.ToString() ?? "none"}).");
        }

        CookId = cookId;
        CustomerUserId = customerUserId;
    }
}
