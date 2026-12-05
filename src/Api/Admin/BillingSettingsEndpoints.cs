using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Billing;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Admin;

/// <param name="DueDays">Payment term in days from an invoice's creation.</param>
public sealed record BillingSettingsResponse(string? CardNumber, string? CardHolder, int DueDays);

/// <summary>No card number (and no holder) clears the card.</summary>
public sealed record BillingSettingsRequest(string? CardNumber, string? CardHolder, int? DueDays);

/// <summary>
/// <c>GET/PUT /api/admin/billing/settings</c> (owner only, plan decisions 5, 10): the platform card every invoice
/// message carries and the payment term. Kept in <c>settings</c> (the step 14 Settings page reuses this form). The
/// card is the owner's data: shown to the owner, masked in the audit log, never logged.
/// </summary>
public static class BillingSettingsEndpoints
{
    public const int MaxHolderLength = 64;

    public static IEndpointRouteBuilder MapBillingSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/billing").RequireAuthorization(Policies.Owner);
        group.MapGet("settings", GetAsync);
        group.MapPut("settings", PutAsync);
        return endpoints;
    }

    private static async Task<BillingSettingsResponse> GetAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var card = await BillingSettings.PaymentDetailsAsync(db, cancellationToken);
        return new BillingSettingsResponse(card?.CardNumber, card?.CardHolder, await BillingSettings.DueDaysAsync(db, cancellationToken));
    }

    private static async Task<Results<Ok<BillingSettingsResponse>, ValidationProblem>> PutAsync(
        BillingSettingsRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        string? number = null;
        if (!string.IsNullOrWhiteSpace(request.CardNumber))
        {
            var digits = request.CardNumber.Replace(" ", "", StringComparison.Ordinal);
            if (digits.Length != 16 || !digits.All(char.IsAsciiDigit))
            {
                errors["cardNumber"] = ["16 digits."];
            }
            else
            {
                number = string.Join(' ', Enumerable.Range(0, 4).Select(i => digits.Substring(i * 4, 4)));
            }
        }

        var holder = string.IsNullOrWhiteSpace(request.CardHolder) ? null : request.CardHolder.Trim();
        if (holder is not null && (holder.Length > MaxHolderLength || string.IsNullOrWhiteSpace(request.CardNumber)))
        {
            errors["cardHolder"] = [$"Up to {MaxHolderLength} characters, with a card number."];
        }

        if (request.DueDays is not (>= 1 and <= BillingRules.MaxDueDays))
        {
            errors["dueDays"] = [$"From 1 to {BillingRules.MaxDueDays}."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var before = await GetAsync(db, cancellationToken);
        if (number is null)
        {
            await db.Settings.Where(setting => setting.Key == BillingSettings.PaymentDetailsKey).ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            await BillingSettings.SetAsync(
                db, BillingSettings.PaymentDetailsKey,
                JsonSerializer.Serialize(new Dictionary<string, string?> { ["card_number"] = number, ["card_holder"] = holder }), cancellationToken);
        }

        await BillingSettings.SetAsync(db, BillingSettings.DueDaysKey, request.DueDays!.Value.ToString(CultureInfo.InvariantCulture), cancellationToken);
        var after = new BillingSettingsResponse(number, holder, request.DueDays.Value);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            Action = "billing.settings",
            Entity = "settings",
            EntityId = "billing",
            Before = Snapshot(before),
            After = Snapshot(after),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(after);
    }

    /// <summary>"8600 **** **** 9012": enough to tell cards apart in the audit log.</summary>
    public static string? Mask(string? number) =>
        number is { Length: 19 } ? $"{number[..4]} **** **** {number[^4..]}" : number is null ? null : "****";

    private static string Snapshot(BillingSettingsResponse settings) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["card_number"] = Mask(settings.CardNumber),
        ["card_holder"] = settings.CardHolder,
        ["due_days"] = settings.DueDays,
    });
}
