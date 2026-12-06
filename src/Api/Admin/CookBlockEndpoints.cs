using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Billing;
using Oshpazim.Domain;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Conventions;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

/// <summary>Body of <c>/block</c> and <c>/unblock</c>: a reason of 3 to 500 characters (trimmed).</summary>
public sealed record CookBlockRequest(string? Reason);

/// <summary>
/// "Bloklash" / "Blokdan chiqarish" of the cook card (owner only, audited with a reason). Block is the status edit to
/// <c>suspended</c> with the same menu clean-up as <c>PUT /api/admin/cooks/{id}</c>; unblock restores the status the
/// cook had before the block. Neither messages the cook.
/// </summary>
public static class CookBlockEndpoints
{
    public const int MinReasonLength = 3;
    public const int MaxReasonLength = 500;

    public static IEndpointRouteBuilder MapCookBlockEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Owner);
        group.MapPost("cooks/{id:long}/block", BlockAsync);
        group.MapPost("cooks/{id:long}/unblock", UnblockAsync);
        return endpoints;
    }

    private static Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem>> BlockAsync(
        long id, CookBlockRequest? request, ClaimsPrincipal user, PlatformStats stats, OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        ChangeAsync(id, request, user, stats, db, urls, block: true, cancellationToken);

    private static Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem>> UnblockAsync(
        long id, CookBlockRequest? request, ClaimsPrincipal user, PlatformStats stats, OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        ChangeAsync(id, request, user, stats, db, urls, block: false, cancellationToken);

    private static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem>> ChangeAsync(
        long id,
        CookBlockRequest? request,
        ClaimsPrincipal user,
        PlatformStats stats,
        OshpazimDbContext db,
        ImageUrls urls,
        bool block,
        CancellationToken cancellationToken)
    {
        var reason = request?.Reason?.Trim() ?? "";
        if (reason.Length is < MinReasonLength or > MaxReasonLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["reason"] = [$"From {MinReasonLength} to {MaxReasonLength} characters."],
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdminCookEndpoints.LockCookAsync(db, id, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (cook is null)
        {
            return TypedResults.NotFound();
        }

        if (block == (cook.Status == CookStatus.Suspended))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["status"] = [block ? "The cook is already blocked." : "The cook is not blocked."],
            });
        }

        var before = StatusJson(cook.Status);
        cook.Status = block ? CookStatus.Suspended : await UnblockedStatusAsync(db, cook, stats.Now, cancellationToken);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = cook.Id,
            Action = block ? "cook.block" : "cook.unblock",
            Entity = "cooks",
            EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
            Before = before,
            After = StatusJson(cook.Status),
            Reason = reason,
        });
        await db.SaveChangesAsync(cancellationToken);
        if (block)
        {
            await AdminCookEndpoints.UnscheduleMenusAsync(db, id, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (await AdminCookEndpoints.GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
    }

    /// <summary>
    /// The status from before the block, then the billing recovery rule (<see cref="CookStatusRecovery"/>): a debt paid
    /// or cancelled during the block makes a past_due cook active, a payment makes a trial cook active. The opposite way
    /// (an invoice that fell overdue during the block) is left to TrialAndDueChecks, as for any working cook.
    /// </summary>
    private static async Task<CookStatus> UnblockedStatusAsync(OshpazimDbContext db, Cook cook, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var restored = await StatusBeforeBlockAsync(db, cook, now, cancellationToken);
        return CookStatusRecovery.Next(
            restored,
            paid: restored == CookStatus.Trial && await CookStatusRecovery.HasPaidAsync(db, cook.Id, cancellationToken),
            overdue: restored == CookStatus.PastDue && await CookStatusRecovery.HasOverdueAsync(db, cook.Id, now, cancellationToken));
    }

    /// <summary>
    /// The status from before the latest change to <c>suspended</c> (a block, or an edit in "Umumiy"); a cook with no
    /// such record (suspended by a job or by hand in the database) goes back to trial while it has trial left, else active.
    /// </summary>
    private static async Task<CookStatus> StatusBeforeBlockAsync(OshpazimDbContext db, Cook cook, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var entries = await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(entry => entry.CookId == cook.Id && (entry.Action == "cook.block" || entry.Action == "cook.update"))
            .OrderByDescending(entry => entry.Id)
            .Select(entry => new { entry.Before, entry.After })
            .ToListAsync(cancellationToken);
        foreach (var entry in entries)
        {
            if (ReadStatus(entry.After) == CookStatus.Suspended && ReadStatus(entry.Before) is { } previous && previous != CookStatus.Suspended)
            {
                return previous;
            }
        }

        return cook.TrialEndsAt > now ? CookStatus.Trial : CookStatus.Active;
    }

    private static CookStatus? ReadStatus(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var value = document.RootElement.TryGetProperty("status", out var status) ? status.GetString() : null;
        return Enum.GetValues<CookStatus>().Select(candidate => (CookStatus?)candidate)
            .FirstOrDefault(candidate => SnakeCaseEnum.ToSnakeCase(candidate!.Value.ToString()) == value);
    }

    private static string StatusJson(CookStatus status) =>
        JsonSerializer.Serialize(new { status = SnakeCaseEnum.ToSnakeCase(status.ToString()) });
}
