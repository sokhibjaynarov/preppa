using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;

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
    /// </summary>
    /// <param name="name">The cook's or the kitchen's name, 1–64 characters (it becomes the bot's name).</param>
    /// <param name="district">1–64 characters.</param>
    public static async Task<Results<Created<CookDetailResponse>, ValidationProblem, ProblemHttpResult, NotFound>> CreateAsync(
        [FromForm] string? name,
        [FromForm] string? district,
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

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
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
                CreatedAt = now,
            };
            db.Cooks.Add(cook);
            await db.SaveChangesAsync(cancellationToken);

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

            return await AdminCookCard.GetAsync(cook.Id, user, stats, db, urls, cancellationToken) is { Result: Ok<CookDetailResponse> { Value: { } detail } }
                ? TypedResults.Created($"/api/admin/cooks/{cook.Id.ToString(CultureInfo.InvariantCulture)}", detail)
                : TypedResults.NotFound();
        }
    }
}
