namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>The cook whose data the current scope may read and write. Null means no tenant.</summary>
public interface ICookTenant
{
    long? CookId { get; }
}
