namespace Oshpazim.Infrastructure.Persistence.Tenancy;

/// <summary>A cook-scoped context tried to insert, update or delete another cook's row.</summary>
public sealed class CrossTenantWriteException(string message) : InvalidOperationException(message);
