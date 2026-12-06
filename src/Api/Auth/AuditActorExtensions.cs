using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Audit;

namespace Oshpazim.Api.Auth;

/// <summary>
/// Who a cook panel request acts as, for <c>audit_log</c>: the cook, or an owner acting as the cook in the live
/// impersonation session that <see cref="AdminTokenRevalidation"/> found for this request.
/// </summary>
public static class AuditActorExtensions
{
    private static readonly object LiveImpersonationKey = new();

    /// <summary>The live session behind this request's impersonation token, or null for any other request.</summary>
    public static LiveImpersonation? GetLiveImpersonation(this HttpContext http) =>
        http.Items.TryGetValue(LiveImpersonationKey, out var live) ? live as LiveImpersonation : null;

    /// <summary>
    /// The actor of an audited cook panel change: the cook (<see cref="AuditActor.Cook"/>), or the owner acting as the
    /// cook (only owners get a writing session) with the session's reason and id. Cook tokens only.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A read-only impersonation session (it must never reach a write), or an impersonation token whose session was not
    /// checked for this request.
    /// </exception>
    public static AuditActor GetAuditActor(this HttpContext http)
    {
        var user = http.User;
        if (user.GetImpersonation() is not { } impersonation)
        {
            return AuditActor.Cook(user.GetUserId());
        }

        if (!impersonation.CanWrite)
        {
            throw new InvalidOperationException("A read-only impersonation session cannot write.");
        }

        if (http.GetLiveImpersonation() is not { } live || live.SessionId != impersonation.SessionId)
        {
            throw new InvalidOperationException("The impersonation session was not checked for this request.");
        }

        return new AuditActor(AuditActorType.Owner, impersonation.AdminUserId, user.GetCookId(), live.Reason, live.SessionId);
    }

    internal static void SetLiveImpersonation(this HttpContext http, LiveImpersonation live) =>
        http.Items[LiveImpersonationKey] = live;
}
