using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain.Cooks;
using Preppa.Domain.Menus;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <summary>
/// The owner's edit of a cook's "Umumiy" tab. Only what the request mentions changes, so a save never puts back a value
/// that a block, a payment or a job changed meanwhile; a null sent on purpose clears plan, source or notes. The
/// <c>expected…</c> fields are what the admin was looking at: if the cook no longer has that value, nothing is saved.
/// </summary>
public sealed class UpdateCookRequest
{
    public CookStatus? Status { get; init { field = value; HasStatus = true; } }

    public long? PlanId { get; init { field = value; HasPlanId = true; } }

    public string? Source { get; init { field = value; HasSource = true; } }

    public string? Notes { get; init { field = value; HasNotes = true; } }

    public CookStatus? ExpectedStatus { get; init; }

    /// <summary>Null means "no plan", so whether it was sent is tracked apart.</summary>
    public long? ExpectedPlanId { get; init { field = value; HasExpectedPlanId = true; } }

    [JsonIgnore]
    public bool HasStatus { get; private init; }

    [JsonIgnore]
    public bool HasPlanId { get; private init; }

    [JsonIgnore]
    public bool HasSource { get; private init; }

    [JsonIgnore]
    public bool HasNotes { get; private init; }

    [JsonIgnore]
    public bool HasExpectedPlanId { get; private init; }
}

/// <param name="ExpectedTrialEndsAt">The trial end the admin was looking at; when it has moved, nothing is added.</param>
public sealed record ExtendTrialRequest(int Days, DateTimeOffset? ExpectedTrialEndsAt = null);

/// <summary>
/// The owner's changes of a cook: the "Umumiy" edit and more trial days. Each locks the cook first
/// (<see cref="LockCookAsync"/>) and leaves an <c>audit_log</c> row.
/// </summary>
internal static partial class AdminCookEdits
{
    public const int MaxNotesLength = 2000;
    public const int MaxTrialExtensionDays = 90;

    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex SourcePattern();

    /// <summary>
    /// Locks the cook row (FOR UPDATE) for an owner's edit: two edits run one at a time on fresh data, and a menu
    /// publish (it takes the cook FOR SHARE before the menu) waits for the edit and sees its status.
    /// </summary>
    public static async Task LockCookAsync(PreppaDbContext db, long id, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {id} FOR UPDATE", cancellationToken);

    public static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        long id,
        UpdateCookRequest request,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUrls urls,
        CancellationToken cancellationToken)
    {
        var source = string.IsNullOrWhiteSpace(request.Source) ? null : request.Source.Trim();
        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (await ValidateAsync(db, id, request, source, notes, cancellationToken) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCookAsync(db, id, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (cook is null)
        {
            return TypedResults.NotFound();
        }

        if (ChangedSinceRead(request, cook) is { } conflict)
        {
            return conflict;
        }

        var wasSuspended = cook.Status == CookStatus.Suspended;
        Apply(db, user, cook, request, source, notes);
        await db.SaveChangesAsync(cancellationToken);

        // "suspended: Yangi menyu chiqarib bo'lmaydi": a menu scheduled for later is not published either. Publishing
        // takes the cook row FOR SHARE before the menu, so with the cook locked here no menu opens in between; the
        // status checks keep an already open menu as it is.
        if (!wasSuspended && cook.Status == CookStatus.Suspended)
        {
            await UnscheduleMenusAsync(db, id, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (await AdminCookCard.GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
    }

    /// <summary>What is wrong with the edit's values, by field; null when nothing is.</summary>
    private static async Task<Dictionary<string, string[]>?> ValidateAsync(
        PreppaDbContext db, long id, UpdateCookRequest request, string? source, string? notes, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.HasStatus && request.Status is null)
        {
            errors["status"] = ["Status is required."];
        }

        if (source is not null && !SourcePattern().IsMatch(source))
        {
            errors["source"] = ["Lowercase letters, digits and _ only, up to 32."];
        }

        if (notes?.Length > MaxNotesLength)
        {
            errors["notes"] = [$"At most {MaxNotesLength} characters."];
        }

        if (request.PlanId is { } planId)
        {
            var plan = await db.Plans.AsNoTracking().Where(row => row.Id == planId).Select(row => new { row.Active }).SingleOrDefaultAsync(cancellationToken);
            if (plan is null)
            {
                errors["planId"] = ["No such plan."];
            }
            else if (!plan.Active && !await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(cook => cook.Id == id && cook.PlanId == planId, cancellationToken))
            {
                // A deactivated plan stays with its cooks but is given to no one new.
                errors["planId"] = ["The plan is inactive."];
            }
        }

        return errors.Count == 0 ? null : errors;
    }

    /// <summary>409 when the cook has another status or plan than the admin was looking at (<c>expected…</c>), else null.</summary>
    private static ProblemHttpResult? ChangedSinceRead(UpdateCookRequest request, Cook cook)
    {
        if (request.ExpectedStatus is { } expected && expected != cook.Status)
        {
            return Changed("status_changed");
        }

        if (request.HasExpectedPlanId && request.ExpectedPlanId != cook.PlanId)
        {
            return Changed("plan_changed");
        }

        return null;
    }

    /// <summary>Puts on the cook what the request mentions, with an audit row when that changed anything.</summary>
    private static void Apply(PreppaDbContext db, ClaimsPrincipal user, Cook cook, UpdateCookRequest request, string? source, string? notes)
    {
        var before = Snapshot(cook);
        cook.Status = request.Status ?? cook.Status;
        cook.PlanId = request.HasPlanId ? request.PlanId : cook.PlanId;
        cook.Source = request.HasSource ? source : cook.Source;
        cook.Notes = request.HasNotes ? notes : cook.Notes;
        var after = Snapshot(cook);
        if (before != after)
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = user.GetUserId(),
                CookId = cook.Id,
                Action = "cook.update",
                Entity = "cooks",
                EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
                Before = before,
                After = after,
            });
        }
    }

    /// <summary>409: the cook changed since the admin's page read it; the title names what changed.</summary>
    private static ProblemHttpResult Changed(string title) => TypedResults.Problem(title: title, statusCode: StatusCodes.Status409Conflict);

    /// <summary>Scheduled menus of a cook that just became suspended go back to draft; their posts are dropped.</summary>
    public static async Task UnscheduleMenusAsync(PreppaDbContext db, long id, CancellationToken cancellationToken)
    {
        var scheduled = db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.CookId == id && menu.Status == MenuStatus.Scheduled)
            .Select(menu => menu.Id);
        await db.MenuPosts.IgnoreQueryFilters([TenantFilter.Name])
            .Where(post => post.CookId == id && scheduled.Contains(post.MenuId))
            .ExecuteDeleteAsync(cancellationToken);
        await db.DailyMenus.IgnoreQueryFilters([TenantFilter.Name])
            .Where(menu => menu.CookId == id && menu.Status == MenuStatus.Scheduled)
            .ExecuteUpdateAsync(
                set => set.SetProperty(menu => menu.Status, MenuStatus.Draft).SetProperty(menu => menu.PublishAt, (DateTimeOffset?)null),
                cancellationToken);
    }

    public static async Task<Results<Ok<CookDetailResponse>, NotFound, ValidationProblem, ProblemHttpResult>> ExtendTrialAsync(
        long id,
        ExtendTrialRequest request,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUrls urls,
        CancellationToken cancellationToken)
    {
        if (request.Days is < 1 or > MaxTrialExtensionDays)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["days"] = [$"From 1 to {MaxTrialExtensionDays}."] });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCookAsync(db, id, cancellationToken);
        var cook = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (cook is null)
        {
            return TypedResults.NotFound();
        }

        if (cook.Status != CookStatus.Trial)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Only a cook on trial has a trial to extend."] });
        }

        if (cook.OwnerUserId is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["A cook with no owner has no trial yet; it starts when the cook is handed over."] });
        }

        if (request.ExpectedTrialEndsAt is { } expectedEnd && expectedEnd != cook.TrialEndsAt)
        {
            return Changed("trial_changed");
        }

        var before = Snapshot(cook);
        var now = stats.Now;

        // An expired trial restarts from now, a running one gets the days on top.
        cook.TrialEndsAt = (cook.TrialEndsAt is { } end && end > now ? end : now).AddDays(request.Days);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            CookId = cook.Id,
            Action = "cook.extend_trial",
            Entity = "cooks",
            EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
            Before = before,
            After = Snapshot(cook),
            Reason = $"+{request.Days.ToString(CultureInfo.InvariantCulture)} days",
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (await AdminCookCard.GetAsync(id, user, stats, db, urls, cancellationToken)).Result switch
        {
            Ok<CookDetailResponse> ok => ok,
            _ => TypedResults.NotFound(),
        };
    }

    private static string Snapshot(Cook cook) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["status"] = SnakeCaseEnum.ToSnakeCase(cook.Status.ToString()),
        ["plan_id"] = cook.PlanId,
        ["source"] = cook.Source,
        ["notes"] = cook.Notes,
        ["trial_ends_at"] = cook.TrialEndsAt,
    });
}
