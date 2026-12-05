using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Audit;

/// <summary>
/// Who an <c>audit_log</c> row names as the actor of a cook panel change: the cook (<see cref="AuditActorType.Cook"/>,
/// their <c>users.id</c>), or an owner acting as the cook ("Oshpaz nomidan kirish": <see cref="AuditActorType.Owner"/>,
/// the owner's <c>users.id</c>, and <see cref="ImpersonatingCookId"/> = the cook).
/// </summary>
public sealed record AuditActor(AuditActorType Type, long? UserId, long? ImpersonatingCookId)
{
    /// <summary>The cook in their own panel.</summary>
    public static AuditActor Cook(long userId) => new(AuditActorType.Cook, userId, null);
}
