namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>
/// Scoped tenant holder. Authentication (or a job, per cook) sets it once per scope;
/// switching to another cook inside the same scope is a bug and throws.
/// </summary>
public sealed class CookTenant : ICookTenant
{
    public long? CookId { get; private set; }

    public void Set(long cookId)
    {
        if (CookId is long current && current != cookId)
        {
            throw new InvalidOperationException(
                $"The scope already belongs to cook {current} and cannot switch to cook {cookId}.");
        }

        CookId = cookId;
    }
}
