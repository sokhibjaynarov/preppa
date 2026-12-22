using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Api.Auth;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <param name="Cooks">Cooks on the plan now (any status).</param>
public sealed record PlanResponse(long Id, string Name, long MonthlyPrice, long PerOrderPrice, int TrialDays, bool Active, int Cooks);

/// <summary>A new plan; every field is required (a missing price must not become 0).</summary>
public sealed record CreatePlanRequest(string? Name, long? MonthlyPrice, long? PerOrderPrice, int? TrialDays);

public sealed record UpdatePlanRequest(string? Name, long? MonthlyPrice, long? PerOrderPrice, int? TrialDays, bool? Active);

/// <summary>
/// Step 11 plans (SPEC "Super-admin panel" 5): <c>GET /api/admin/plans</c> for owner and support (the cooks list
/// filters by plan), create and edit for the owner only, with audit. There is no delete: a plan is deactivated
/// (<c>active = false</c>) and stays with its cooks. A price change affects only invoices generated later.
/// </summary>
public static class PlanEndpoints
{
    private const string UniqueNameIndex = "ix_plans_name_lower";

    public static IEndpointRouteBuilder MapPlanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin);
        group.MapGet("plans", ListAsync);
        group.MapPost("plans", CreateAsync).RequireAuthorization(Policies.Owner);
        group.MapPut("plans/{id:long}", UpdateAsync).RequireAuthorization(Policies.Owner);
        return endpoints;
    }

    private static async Task<List<PlanResponse>> ListAsync(PreppaDbContext db, CancellationToken cancellationToken)
    {
        var cooks = db.Cooks.IgnoreQueryFilters([TenantFilter.Name]);
        return await db.Plans.AsNoTracking()
            .OrderByDescending(plan => plan.Active).ThenBy(plan => plan.MonthlyPrice).ThenBy(plan => plan.Id)
            .Select(plan => new PlanResponse(
                plan.Id, plan.Name, plan.MonthlyPrice, plan.PerOrderPrice, plan.TrialDays, plan.Active,
                cooks.Count(cook => cook.PlanId == plan.Id)))
            .ToListAsync(cancellationToken);
    }

    private static async Task<Results<Created<PlanResponse>, ValidationProblem>> CreateAsync(
        CreatePlanRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        if (Validate(request.Name, request.MonthlyPrice, request.PerOrderPrice, request.TrialDays) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var plan = new Plan
        {
            Name = request.Name!.Trim(),
            MonthlyPrice = request.MonthlyPrice!.Value,
            PerOrderPrice = request.PerOrderPrice!.Value,
            TrialDays = request.TrialDays!.Value,
        };
        if (await NameTakenAsync(db, plan.Name, null, cancellationToken))
        {
            return NameTaken();
        }

        // The audit row needs the plan's id, so there are two writes: one transaction keeps them together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Plans.Add(plan);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            db.AuditLog.Add(Audit(user, "plan.create", plan, before: null));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            return NameTaken();
        }

        return TypedResults.Created($"/api/admin/plans/{plan.Id}", Response(plan, 0));
    }

    private static async Task<Results<Ok<PlanResponse>, NotFound, ValidationProblem>> UpdateAsync(
        long id, UpdatePlanRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        var errors = Validate(request.Name, request.MonthlyPrice, request.PerOrderPrice, request.TrialDays) ?? [];
        if (request.Active is null)
        {
            errors["active"] = ["Active is required."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var plan = await db.Plans.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (plan is null)
        {
            return TypedResults.NotFound();
        }

        var name = request.Name!.Trim();
        if (await NameTakenAsync(db, name, id, cancellationToken))
        {
            return NameTaken();
        }

        var before = Snapshot(plan);
        plan.Name = name;
        plan.MonthlyPrice = request.MonthlyPrice!.Value;
        plan.PerOrderPrice = request.PerOrderPrice!.Value;
        plan.TrialDays = request.TrialDays!.Value;
        plan.Active = request.Active!.Value;
        if (Snapshot(plan) != before)
        {
            db.AuditLog.Add(Audit(user, "plan.update", plan, before));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            return NameTaken();
        }

        var cooks = await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(cook => cook.PlanId == id, cancellationToken);
        return TypedResults.Ok(Response(plan, cooks));
    }

    private static Dictionary<string, string[]>? Validate(string? name, long? monthlyPrice, long? perOrderPrice, int? trialDays)
    {
        var errors = PlanRules.Validate(name, monthlyPrice ?? 0, perOrderPrice ?? 0, trialDays ?? 0);
        if (monthlyPrice is null)
        {
            errors["monthlyPrice"] = ["Monthly price is required."];
        }

        if (perOrderPrice is null)
        {
            errors["perOrderPrice"] = ["Per-order price is required."];
        }

        if (trialDays is null)
        {
            errors["trialDays"] = ["Trial days are required."];
        }

        return errors.Count == 0 ? null : errors;
    }

    private static Task<bool> NameTakenAsync(PreppaDbContext db, string name, long? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.ToLowerInvariant();
        return db.Plans.AnyAsync(plan => plan.Name.ToLower() == lower && plan.Id != exceptId, cancellationToken);
    }

    private static ValidationProblem NameTaken() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["A plan with this name exists."] });

    private static bool IsNameConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: UniqueNameIndex };

    private static PlanResponse Response(Plan plan, int cooks) =>
        new(plan.Id, plan.Name, plan.MonthlyPrice, plan.PerOrderPrice, plan.TrialDays, plan.Active, cooks);

    private static AuditLogEntry Audit(ClaimsPrincipal user, string action, Plan plan, string? before) => new()
    {
        ActorType = AuditActorType.Owner,
        ActorUserId = user.GetUserId(),
        Action = action,
        Entity = "plan",
        EntityId = plan.Id.ToString(CultureInfo.InvariantCulture),
        Before = before,
        After = Snapshot(plan),
    };

    private static string Snapshot(Plan plan) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["name"] = plan.Name,
        ["monthly_price"] = plan.MonthlyPrice,
        ["per_order_price"] = plan.PerOrderPrice,
        ["trial_days"] = plan.TrialDays,
        ["active"] = plan.Active,
    });
}
