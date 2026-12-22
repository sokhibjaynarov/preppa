using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <summary>Never a phone: the list is for choosing whom to demote or remove.</summary>
public sealed record AdminUserDto(long Id, string Name, string? Username, AdminRole Role, DateTimeOffset CreatedAt, bool IsSelf);

public sealed record AdminUserList(IReadOnlyList<AdminUserDto> Items);

public sealed record AdminRoleRequest(string? Role);

public enum AdminChange
{
    Done,
    NotFound,
    Self,
    LastOwner,
}

/// <summary>
/// Role change and removal of admins. Both run inside the caller's transaction: they lock every owner row (and the
/// target) <c>FOR UPDATE</c> before counting owners, so two owners demoting each other at once cannot leave none. A
/// removal deletes the <c>admin_users</c> row: every token check reads that table, so the admin's token and impersonation
/// sessions stop working at once (the sessions cascade; the audit trail stays in <c>audit_log</c>).
/// </summary>
public static class AdminRoster
{
    public const string Entity = "admin_users";

    /// <param name="callerUserId"><c>users.id</c> of the owner who acts; they never change themselves.</param>
    /// <param name="adminId"><c>admin_users.id</c> of the target.</param>
    public static async Task<AdminChange> ChangeRoleAsync(
        PreppaDbContext db, long callerUserId, long adminId, AdminRole role, CancellationToken cancellationToken)
    {
        var (target, owners) = await LockAsync(db, adminId, cancellationToken);
        if (target is null)
        {
            return AdminChange.NotFound;
        }

        if (target.UserId == callerUserId)
        {
            return AdminChange.Self;
        }

        if (target.Role == role)
        {
            return AdminChange.Done;
        }

        if (target.Role == AdminRole.Owner && owners <= 1)
        {
            return AdminChange.LastOwner;
        }

        await db.AdminUsers.Where(row => row.Id == adminId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Role, role), cancellationToken);
        db.AuditLog.Add(Audit(callerUserId, "admin.role_change", adminId, before: target.Role, after: role));
        await db.SaveChangesAsync(cancellationToken);
        return AdminChange.Done;
    }

    public static async Task<AdminChange> RemoveAsync(
        PreppaDbContext db, long callerUserId, long adminId, CancellationToken cancellationToken)
    {
        var (target, owners) = await LockAsync(db, adminId, cancellationToken);
        if (target is null)
        {
            return AdminChange.NotFound;
        }

        if (target.UserId == callerUserId)
        {
            return AdminChange.Self;
        }

        if (target.Role == AdminRole.Owner && owners <= 1)
        {
            return AdminChange.LastOwner;
        }

        await db.AdminUsers.Where(row => row.Id == adminId).ExecuteDeleteAsync(cancellationToken);
        db.AuditLog.Add(Audit(callerUserId, "admin.remove", adminId, before: target.Role, after: null));
        await db.SaveChangesAsync(cancellationToken);
        return AdminChange.Done;
    }

    private static async Task<(AdminUser? Target, int Owners)> LockAsync(PreppaDbContext db, long adminId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT id FROM admin_users WHERE role = 'owner' OR id = {adminId} ORDER BY id FOR UPDATE", cancellationToken);
        var target = await db.AdminUsers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == adminId, cancellationToken);
        return (target, await db.AdminUsers.CountAsync(row => row.Role == AdminRole.Owner, cancellationToken));
    }

    private static AuditLogEntry Audit(long callerUserId, string action, long adminId, AdminRole before, AdminRole? after) => new()
    {
        ActorType = AuditActorType.Owner,
        ActorUserId = callerUserId,
        Action = action,
        Entity = Entity,
        EntityId = adminId.ToString(CultureInfo.InvariantCulture),
        Before = JsonSerializer.Serialize(new { role = Name(before) }),
        After = after is { } role ? JsonSerializer.Serialize(new { role = Name(role) }) : null,
    };

    internal static string Name(AdminRole role) => role.ToString().ToLowerInvariant();
}

/// <summary><c>GET /api/admin/admins</c>, <c>PUT /api/admin/admins/{id}</c> and <c>POST /api/admin/admins/{id}/remove</c> (owner only).</summary>
public static class AdminUserEndpoints
{
    private static readonly string[] Filters = [TenantFilter.Name];

    public static IEndpointRouteBuilder MapAdminUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/admins").RequireAuthorization(Policies.Owner);
        group.MapGet("", ListAsync);
        group.MapPut("{id:long}", ChangeRoleAsync);
        group.MapPost("{id:long}/remove", RemoveAsync);
        return endpoints;
    }

    private static async Task<AdminUserList> ListAsync(ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var self = user.GetUserId();
        var rows = await (
                from admin in db.AdminUsers.AsNoTracking()
                join person in db.Users.IgnoreQueryFilters(Filters).AsNoTracking() on admin.UserId equals person.Id
                orderby admin.Role, admin.Id
                select new { admin.Id, admin.UserId, person.FirstName, person.Username, admin.Role, admin.CreatedAt })
            .ToListAsync(cancellationToken);
        return new AdminUserList([.. rows.Select(row => new AdminUserDto(row.Id, row.FirstName, row.Username, row.Role, row.CreatedAt, row.UserId == self))]);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> ChangeRoleAsync(
        long id, AdminRoleRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<AdminRole>(request.Role, ignoreCase: true, out var role) || !Enum.IsDefined(role) || request.Role!.All(char.IsAsciiDigit))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["owner or support."] });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await AdminRoster.ChangeRoleAsync(db, user.GetUserId(), id, role, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Respond(result, "role");
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> RemoveAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await AdminRoster.RemoveAsync(db, user.GetUserId(), id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Respond(result, "id");
    }

    private static Results<NoContent, NotFound, ValidationProblem> Respond(AdminChange result, string field) => result switch
    {
        AdminChange.Done => TypedResults.NoContent(),
        AdminChange.NotFound => TypedResults.NotFound(),
        AdminChange.Self => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = ["You cannot change yourself."] }),
        _ => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = ["The last owner stays."] }),
    };
}
