using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Http;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Admin;

/// <summary>A cook the owner makes in the panel, to hand over later (docs/superpowers/specs/2026-12-10-cook-handover.md).</summary>
internal static class AdminCookCreation
{
    /// <summary><c>cooks.source</c> of a cook the owner made in the panel.</summary>
    public const string AdminMadeSource = "admin";

    /// <summary>
    /// <c>POST /api/admin/cooks</c> (owner only): a trial cook with no owner, no bot, no trial end and no plan (its
    /// trial starts when it is handed over), the platform's default work days, source <c>admin</c>. With a photo it is
    /// stored as the cook's (later the bot's) photo; a rejected photo makes no cook. Multipart, so a photo can come along.
    /// The same request again (its answer was lost) answers the cook it made, unchanged: a second one could not be deleted.
    /// </summary>
    /// <param name="name">The cook's or the kitchen's name, 1–64 characters (it becomes the bot's name).</param>
    /// <param name="district">1–64 characters.</param>
    /// <param name="clientRequestId">The dialog's own id (<see cref="CreationRequests"/>).</param>
    public static async Task<Results<Created<CookDetailResponse>, Ok<CookDetailResponse>, ValidationProblem, ProblemHttpResult, NotFound>> CreateAsync(
        [FromForm] string? name,
        [FromForm] string? district,
        [FromForm] Guid? clientRequestId,
        IFormFile? file,
        ClaimsPrincipal user,
        PlatformStats stats,
        PreppaDbContext db,
        ImageUploads uploads,
        ImageUrls urls,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        name = SingleLine.Of(name) ?? "";
        district = SingleLine.Of(district) ?? "";
        var errors = new Dictionary<string, string[]>();
        if (name.Length is 0 or > BotProfileLimits.Name)
        {
            errors["name"] = [$"1–{BotProfileLimits.Name} characters."];
        }

        if (district.Length is 0 or > CookRegistration.MaxDistrictLength)
        {
            errors["district"] = [$"1–{CookRegistration.MaxDistrictLength} characters."];
        }

        CreationRequests.Check(clientRequestId, errors);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await MadeByAsync(clientRequestId, db, cancellationToken) is { } madeId)
        {
            return await CardAsync(madeId) is { } made ? TypedResults.Ok(made) : TypedResults.NotFound();
        }

        var now = time.GetUtcNow();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var cook = new Cook
            {
                OwnerUserId = null,
                DisplayName = name,
                District = district,
                Status = CookStatus.Trial,
                TrialEndsAt = null,
                PlanId = null,
                WorkDays = await PlatformSettings.DefaultWorkDaysAsync(db, cancellationToken),
                Source = AdminMadeSource,
                ClientRequestId = clientRequestId,
                CreatedAt = now,
            };
            db.Cooks.Add(cook);
            if (!await CreationRequests.SaveNewAsync(db, cancellationToken))
            {
                return await CardAsync((await MadeByAsync(clientRequestId, db, cancellationToken))!.Value) is { } made
                    ? TypedResults.Ok(made)
                    : TypedResults.NotFound();
            }

            // The photo needs the cook's id for its folder; a rejected one rolls the cook back (the transaction is not
            // committed). A photo stored but then not committed is only an orphan in R2.
            if (file is not null)
            {
                var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{cook.Id}/photo", uploads, cancellationToken);
                if (problem is not null)
                {
                    return problem;
                }

                cook.PhotoKey = key;
            }

            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = user.GetUserId(),
                CookId = cook.Id,
                Action = "cook.created_by_admin",
                Entity = "cook",
                EntityId = cook.Id.ToString(CultureInfo.InvariantCulture),
                After = JsonSerializer.Serialize(new
                {
                    display_name = cook.DisplayName,
                    district = cook.District,
                    status = SnakeCaseEnum.ToSnakeCase(cook.Status.ToString()),
                    source = cook.Source,
                    work_days = cook.WorkDays,
                    photo = cook.PhotoKey is not null,
                }),
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();

            return await CardAsync(cook.Id) is { } created
                ? TypedResults.Created($"/api/admin/cooks/{cook.Id.ToString(CultureInfo.InvariantCulture)}", created)
                : TypedResults.NotFound();
        }

        async Task<CookDetailResponse?> CardAsync(long id) =>
            (await AdminCookCard.GetAsync(id, user, stats, db, urls, cancellationToken)).Result is Ok<CookDetailResponse> { Value: { } card } ? card : null;
    }

    /// <summary>The cook an earlier try of this request made.</summary>
    private static async Task<long?> MadeByAsync(Guid? requestId, PreppaDbContext db, CancellationToken cancellationToken) =>
        requestId is null
            ? null
            : await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(cook => cook.ClientRequestId == requestId)
                .Select(cook => (long?)cook.Id).SingleOrDefaultAsync(cancellationToken);
}
