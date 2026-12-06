using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Billing;
using Oshpazim.Api.Owner;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Platform;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Admin;

/// <param name="TrialDays">Trial length for cooks who register from now on (a cook's own trial end never moves).</param>
/// <param name="InvoiceDueDays">Payment term of an invoice, in days from its creation.</param>
/// <param name="NightlyReportTime">Tashkent time of the owner report, <c>HH:mm</c>.</param>
/// <param name="DefaultWorkDays">ISO weekdays (1 = Monday … 7 = Sunday) a new cook starts with, sorted.</param>
public sealed record PlatformSettingsDto(int TrialDays, int InvoiceDueDays, string NightlyReportTime, int[] DefaultWorkDays);

public sealed record PlatformSettingsRequest(int? TrialDays, int? InvoiceDueDays, string? NightlyReportTime, int[]? DefaultWorkDays);

/// <summary>
/// The platform settings kept in <c>settings</c> and what a missing or damaged value falls back to. Each reader is the
/// one place its key is interpreted: registration, the invoice generator and the nightly report call these.
/// </summary>
public static class PlatformSettings
{
    public const string TrialDaysKey = "trial_days";

    public const string DefaultWorkDaysKey = "default_work_days";

    public const int DefaultTrialDays = 14;

    public const int MaxTrialDays = 90;

    public static readonly int[] FallbackWorkDays = [1, 2, 3, 4, 5];

    public static async Task<int> TrialDaysAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var value = await ValueAsync(db, TrialDaysKey, cancellationToken);
        // Step 11 allowed up to 365 days; a value stored then is read as today's maximum, not as the default.
        return value is not null
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            && days >= 1
            ? Math.Min(days, MaxTrialDays)
            : DefaultTrialDays;
    }

    public static async Task<int[]> DefaultWorkDaysAsync(OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var value = await ValueAsync(db, DefaultWorkDaysKey, cancellationToken);
        try
        {
            return value is not null && JsonSerializer.Deserialize<int[]>(value) is { } days && IsValidDays(days)
                ? [.. days.Order()]
                : FallbackWorkDays;
        }
        catch (JsonException)
        {
            return FallbackWorkDays;
        }
    }

    public static async Task<PlatformSettingsDto> ReadAsync(OshpazimDbContext db, CancellationToken cancellationToken) => new(
        await TrialDaysAsync(db, cancellationToken),
        await BillingSettings.DueDaysAsync(db, cancellationToken),
        (await NightlyOwnerReportJob.ReportTimeAsync(db, cancellationToken)).ToString("HH:mm", CultureInfo.InvariantCulture),
        await DefaultWorkDaysAsync(db, cancellationToken));

    /// <summary>Distinct ISO weekdays, at least one.</summary>
    public static bool IsValidDays(int[] days) => days.Length is >= 1 and <= 7 && days.All(day => day is >= 1 and <= 7) && days.Distinct().Count() == days.Length;

    private static Task<string?> ValueAsync(OshpazimDbContext db, string key, CancellationToken cancellationToken) =>
        db.Settings.AsNoTracking().Where(setting => setting.Key == key).Select(setting => (string?)setting.Value).SingleOrDefaultAsync(cancellationToken);
}

/// <summary>
/// <c>GET/PUT /api/admin/settings</c> (owner only): the settings page's platform form. One PUT writes all four keys in a
/// transaction with one <c>settings.update</c> audit row (before and after); a bad value changes nothing.
/// </summary>
public static class PlatformSettingsEndpoints
{
    public static IEndpointRouteBuilder MapPlatformSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/settings").RequireAuthorization(Policies.Owner);
        group.MapGet("", GetAsync);
        group.MapPut("", PutAsync);
        return endpoints;
    }

    private static Task<PlatformSettingsDto> GetAsync(OshpazimDbContext db, CancellationToken cancellationToken) =>
        PlatformSettings.ReadAsync(db, cancellationToken);

    private static async Task<Results<Ok<PlatformSettingsDto>, ValidationProblem>> PutAsync(
        PlatformSettingsRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.TrialDays is not (>= 1 and <= PlatformSettings.MaxTrialDays))
        {
            errors["trialDays"] = [$"From 1 to {PlatformSettings.MaxTrialDays}."];
        }

        if (request.InvoiceDueDays is not (>= 1 and <= BillingRules.MaxDueDays))
        {
            errors["invoiceDueDays"] = [$"From 1 to {BillingRules.MaxDueDays}."];
        }

        if (request.NightlyReportTime is null
            || !TimeOnly.TryParseExact(request.NightlyReportTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var reportTime))
        {
            reportTime = default;
            errors["nightlyReportTime"] = ["HH:mm, from 00:00 to 23:59."];
        }

        if (request.DefaultWorkDays is null || !PlatformSettings.IsValidDays(request.DefaultWorkDays))
        {
            errors["defaultWorkDays"] = ["At least one day, each from 1 (Monday) to 7 (Sunday), none twice."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var after = new PlatformSettingsDto(
            request.TrialDays!.Value,
            request.InvoiceDueDays!.Value,
            reportTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            [.. request.DefaultWorkDays!.Order()]);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var before = await PlatformSettings.ReadAsync(db, cancellationToken);
        await BillingSettings.SetAsync(db, PlatformSettings.TrialDaysKey, after.TrialDays.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await BillingSettings.SetAsync(db, BillingSettings.DueDaysKey, after.InvoiceDueDays.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await BillingSettings.SetAsync(db, NightlyOwnerReportJob.SettingKey, JsonSerializer.Serialize(after.NightlyReportTime), cancellationToken);
        await BillingSettings.SetAsync(db, PlatformSettings.DefaultWorkDaysKey, JsonSerializer.Serialize(after.DefaultWorkDays), cancellationToken);
        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.Owner,
            ActorUserId = user.GetUserId(),
            Action = "settings.update",
            Entity = "settings",
            EntityId = "platform",
            Before = JsonSerializer.Serialize(before, JsonSerializerOptions.Web),
            After = JsonSerializer.Serialize(after, JsonSerializerOptions.Web),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(after);
    }
}
