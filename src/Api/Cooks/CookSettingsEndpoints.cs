using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Telegram.Provisioning;
using Oshpazim.Api.Telegram;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <param name="WorkDays">ISO weekdays, 1 = Monday … 7 = Sunday.</param>
/// <param name="CardNumber">Shown to customers for card transfers; 16 digits, spaces allowed.</param>
/// <param name="CreditBlock">Over a customer's credit limit: block the order (true) or only warn (false).</param>
/// <param name="Language">The cook's own panel and bot language.</param>
/// <param name="NotifyEachOrder">The platform bot tells the cook about every new order (else only the deadline summary).</param>
/// <param name="DefaultDeliveryFee">Delivery to a personal address, whole so'm (SPEC "Manzillar va xarita"); null: unchanged. Sent (0 too) = the cook's explicit answer (start checklist).</param>
/// <param name="DebtRemindersEnabled">"Haftalik qarz eslatmasi" (step 10): Friday 16:00 reminders to customers with a debt; null: unchanged.</param>
public sealed record CookSettingsRequest(
    int[]? WorkDays,
    TimeOnly? DefaultDeadline,
    TimeOnly? DefaultDeliveryFrom,
    TimeOnly? DefaultDeliveryTo,
    string? CardNumber,
    string? CardHolder,
    bool CreditAllowed,
    bool CreditBlock,
    Language Language,
    bool NotifyEachOrder = false,
    long? DefaultDeliveryFee = null,
    bool? DebtRemindersEnabled = null);

public sealed record SubscriptionResponse(CookStatus Status, DateTimeOffset? TrialEndsAt, string? PlanName, long? MonthlyPrice, long? PerOrderPrice);

public sealed record CookBotStatusResponse(string Username, CookBotStatus Status, bool HasMainWebApp);

public sealed record CookSettingsResponse(
    string DisplayName,
    string? PhotoUrl,
    string? District,
    int[] WorkDays,
    TimeOnly? DefaultDeadline,
    TimeOnly? DefaultDeliveryFrom,
    TimeOnly? DefaultDeliveryTo,
    string? CardNumber,
    string? CardHolder,
    bool CreditAllowed,
    bool CreditBlock,
    Language Language,
    bool NotifyEachOrder,
    long DefaultDeliveryFee,
    bool DefaultDeliveryFeeSet,
    bool DebtRemindersEnabled,
    SubscriptionResponse Subscription,
    CookBotStatusResponse? Bot);

/// <summary>
/// Settings (SPEC "Oshpaz paneli" 10): work days, default deadline and delivery window, payment details
/// (<c>{"card_number", "card_holder"}</c> in <c>cooks.payment_details</c>), credit, language, the cook's photo (R2),
/// and — read only — subscription and bot status. Bot name and descriptions: <c>PATCH /api/cook/bot-profile</c>.
/// </summary>
public static class CookSettingsEndpoints
{
    public const int MaxCardHolder = 100;

    public static IEndpointRouteBuilder MapCookSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook").RequireCookTenant();

        group.MapGet("settings", async (ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
            TypedResults.Ok(await LoadAsync(db, user.GetCookId(), urls, cancellationToken)));

        group.MapPut("settings", async Task<Results<Ok<CookSettingsResponse>, ValidationProblem>> (
            CookSettingsRequest request, ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var errors = new Dictionary<string, string[]>();
            var workDays = request.WorkDays ?? [];
            if (workDays.Length == 0 || workDays.Any(day => day is < 1 or > 7) || workDays.Distinct().Count() != workDays.Length)
            {
                errors["workDays"] = ["One or more distinct days, 1 (Monday) to 7 (Sunday)."];
            }

            var card = request.CardNumber is null ? null : new string(request.CardNumber.Where(c => c != ' ').ToArray());
            if (card is { Length: > 0 } && (card.Length != 16 || !card.All(char.IsAsciiDigit)))
            {
                errors["cardNumber"] = ["16 digits."];
            }

            if (request.CardHolder is { Length: > MaxCardHolder })
            {
                errors["cardHolder"] = [$"At most {MaxCardHolder} characters."];
            }

            if (request.DefaultDeliveryFrom is { } from && request.DefaultDeliveryTo is { } to && from > to)
            {
                errors["defaultDeliveryFrom"] = ["Delivery starts before it ends."];
            }

            if (!Enum.IsDefined(request.Language))
            {
                errors["language"] = ["uz or ru."];
            }

            if (request.DefaultDeliveryFee is < 0 or > CookAddressEndpoints.MaxDeliveryFee)
            {
                errors["defaultDeliveryFee"] = [$"0–{CookAddressEndpoints.MaxDeliveryFee} so'm."];
            }

            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            var cookId = user.GetCookId();
            var cook = await db.Cooks.Include(row => row.Owner).SingleAsync(row => row.Id == cookId, cancellationToken);
            cook.WorkDays = [.. workDays.Order()];
            cook.DefaultDeadline = request.DefaultDeadline;
            cook.DefaultDeliveryFrom = request.DefaultDeliveryFrom;
            cook.DefaultDeliveryTo = request.DefaultDeliveryTo;
            cook.PaymentDetails = string.IsNullOrEmpty(card) && string.IsNullOrWhiteSpace(request.CardHolder)
                ? null
                : new JsonObject
                {
                    ["card_number"] = string.IsNullOrEmpty(card) ? null : card,
                    ["card_holder"] = string.IsNullOrWhiteSpace(request.CardHolder) ? null : request.CardHolder.Trim(),
                }.ToJsonString();
            cook.CreditAllowed = request.CreditAllowed;
            cook.CreditBlock = request.CreditBlock;
            cook.NotifyEachOrder = request.NotifyEachOrder;
            if (request.DefaultDeliveryFee is { } fee)
            {
                // Sent on purpose, 0 too: the start checklist's fee step is done (a save without the field leaves it as it is).
                cook.DefaultDeliveryFee = fee;
                cook.DefaultDeliveryFeeSetAt ??= time.GetUtcNow();
            }

            if (request.DebtRemindersEnabled is bool reminders)
            {
                cook.DebtRemindersEnabled = reminders;
            }

            cook.Owner.Language = request.Language;
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(await LoadAsync(db, cookId, urls, cancellationToken));
        });

        group.MapPut("photo", async Task<Results<Ok<CookSettingsResponse>, ProblemHttpResult>> (
            IFormFile? file,
            ClaimsPrincipal user,
            OshpazimDbContext db,
            ImageUploads uploads,
            IImageStore store,
            ImageUrls urls,
            ILogger<CookSettingsResponse> logger,
            BotSetup setup,
            ProvisioningSignal provisioning,
            CancellationToken cancellationToken) =>
        {
            var cookId = user.GetCookId();
            var (key, problem) = await CookPhotos.UploadAsync(file, $"cooks/{cookId}/photo", uploads, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            // The bot's photo follows the cook's (SPEC "Oshpaz botini yaratish" step 6): its photo step is reopened
            // under the bot's lock, and the set-up job sets it from R2.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var bot = await db.CookBots.FirstOrDefaultAsync(cancellationToken);
            if (bot is not null)
            {
                await setup.LockAsync(bot.BotId, cancellationToken);
            }

            var cook = await db.Cooks.SingleAsync(row => row.Id == cookId, cancellationToken);
            var previous = cook.PhotoKey;
            cook.PhotoKey = key;
            await db.SaveChangesAsync(cancellationToken);
            if (bot is not null)
            {
                await setup.OpenAsync(bot, [BotSetupStepKind.Photo], cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            provisioning.Notify();
            await CookPhotos.DeleteQuietlyAsync(store, previous, logger);
            return TypedResults.Ok(await LoadAsync(db, cookId, urls, cancellationToken));
        }).AsPhotoUpload();

        return endpoints;
    }

    private static async Task<CookSettingsResponse> LoadAsync(OshpazimDbContext db, long cookId, ImageUrls urls, CancellationToken cancellationToken)
    {
        var cook = await db.Cooks.AsNoTracking().Include(row => row.Owner).SingleAsync(row => row.Id == cookId, cancellationToken);
        var plan = cook.PlanId is long planId
            ? await db.Plans.AsNoTracking().FirstOrDefaultAsync(row => row.Id == planId, cancellationToken)
            : null;
        var bot = await db.CookBots.AsNoTracking()
            .Select(row => new CookBotStatusResponse(row.Username, row.Status, row.HasMainWebApp == true))
            .FirstOrDefaultAsync(cancellationToken);

        string? card = null, holder = null;
        if (cook.PaymentDetails is { } details)
        {
            using var json = JsonDocument.Parse(details);
            card = json.RootElement.TryGetProperty("card_number", out var number) ? number.GetString() : null;
            holder = json.RootElement.TryGetProperty("card_holder", out var name) ? name.GetString() : null;
        }

        return new CookSettingsResponse(
            cook.DisplayName, urls.For(cook.PhotoKey), cook.District, cook.WorkDays, cook.DefaultDeadline,
            cook.DefaultDeliveryFrom, cook.DefaultDeliveryTo, card, holder, cook.CreditAllowed, cook.CreditBlock,
            cook.Owner.Language,
            cook.NotifyEachOrder,
            cook.DefaultDeliveryFee,
            cook.DefaultDeliveryFeeSetAt is not null,
            cook.DebtRemindersEnabled,
            new SubscriptionResponse(cook.Status, cook.TrialEndsAt, plan?.Name, plan?.MonthlyPrice, plan?.PerOrderPrice),
            bot);
    }
}
