namespace Preppa.Infrastructure.Persistence.Tenancy;

/// <summary>The cook whose data the current scope may read and write, and who is acting.</summary>
public interface ICookTenant
{
    /// <summary>The cook; null means no tenant (platform code).</summary>
    long? CookId { get; }

    /// <summary>
    /// Set when a customer acts through the cook's Mini App (their own session); null when the cook acts;
    /// <see cref="CookTenant.VisitorUserId"/> for a visitor of the cook's public site.
    /// </summary>
    long? CustomerUserId { get; }
}
