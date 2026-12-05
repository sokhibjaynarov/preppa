using Oshpazim.Domain.Platform;

namespace Oshpazim.Infrastructure.Audit;

/// <summary>
/// Who an <c>audit_log</c> row names as the actor of a cook panel change: the cook (<see cref="AuditActorType.Cook"/>,
/// their <c>users.id</c>), or an owner acting as the cook ("Oshpaz nomidan kirish": <see cref="AuditActorType.Owner"/>,
/// the owner's <c>users.id</c>, and <see cref="ImpersonatingCookId"/> = the cook).
/// </summary>
/// <param name="Reason">The impersonation session's reason, written into every change row (<c>audit_log.reason</c>).</param>
/// <param name="SessionId">The <c>impersonation_sessions.id</c> the change was made in.</param>
public sealed record AuditActor(
    AuditActorType Type, long? UserId, long? ImpersonatingCookId, string? Reason = null, long? SessionId = null)
{
    /// <summary>The cook in their own panel.</summary>
    public static AuditActor Cook(long userId) => new(AuditActorType.Cook, userId, null);
}
