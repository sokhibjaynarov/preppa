using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Telegram.Platform;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Images;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Customers;

/// <summary>
/// The customer's first entry and profile (SPEC "Mijoz Mini App'i" 2 and 6, "Mijoz profillari").
/// Onboarding order: the phone is verified through this cook's bot (<c>POST /api/customer/phone</c>, then the contact
/// message at the webhook, which also merges a profile the cook added by phone); only then is the profile created
/// (<c>POST /api/customer/profile</c>); then the office, chosen only among the offices linked to the group the Mini App
/// was opened from (signed group ref, <see cref="GroupRefs"/>): the cook's other client companies stay hidden.
/// The cook's own "customer view" never creates a profile.
/// </summary>
public static class CustomerProfileEndpoints
{
    public const int MaxFirstName = 64;

    public const int MaxOfficeRequestComment = 500;

    private const string UniqueViolation = "23505";

    public static IEndpointRouteBuilder MapCustomerProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        group.MapGet("me", MeAsync);
        group.MapPost("profile", CreateProfileAsync);
        group.MapPatch("profile", PatchProfileAsync);
        group.MapGet("offices", OfficesAsync);
        group.MapPost("write-access", WriteAccessAsync);
        group.MapPost("office-request", OfficeRequestAsync).RequireRateLimiting(RateLimits.OfficeRequests);
        return endpoints;
    }

    private static async Task<Ok<CustomerMeResponse>> MeAsync(
        ClaimsPrincipal user, OshpazimDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        TypedResults.Ok(await LoadMeAsync(db, user, urls, cancellationToken));

    private static async Task<Results<Created<CustomerProfileResponse>, Ok<CustomerProfileResponse>, ProblemHttpResult>> CreateProfileAsync(
        ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        if (await CustomerSession.ProfileAsync(db, user, cancellationToken) is { } existing)
        {
            return TypedResults.Ok(await ProfileResponseAsync(db, existing, cancellationToken));
        }

        if (!await PhoneVerifiedHereAsync(db, user, cancellationToken))
        {
            return CookProblems.Conflict("phone_not_verified", "Share your phone with the cook's bot first.");
        }

        var profile = new CookCustomer { CookId = user.GetCookId(), UserId = user.GetUserId() };
        db.CookCustomers.Add(profile);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // A parallel request created it first.
            db.ChangeTracker.Clear();
            var winner = await CustomerSession.ProfileAsync(db, user, cancellationToken);
            return TypedResults.Ok(await ProfileResponseAsync(db, winner!, cancellationToken));
        }

        return TypedResults.Created("/api/customer/me", await ProfileResponseAsync(db, profile, cancellationToken));
    }

    private static async Task<Results<Ok<CustomerMeResponse>, ValidationProblem, ProblemHttpResult>> PatchProfileAsync(
        CustomerProfilePatch request, ClaimsPrincipal user, OshpazimDbContext db, GroupRefs groupRefs, ImageUrls urls,
        CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return ProfileRequired();
        }

        var firstName = request.FirstName?.Trim();
        if (request.FirstName is not null && firstName is not { Length: > 0 and <= MaxFirstName })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["firstName"] = [$"1–{MaxFirstName} characters."] });
        }

        if (request.OfficeId is long officeId)
        {
            if (!await IsGroupOfficeAsync(db, groupRefs, request.Group, officeId, cancellationToken))
            {
                return CookProblems.BadRequest("office_not_in_group", "Choose one of the offices of the group you came from.");
            }

            profile.OfficeId = officeId;
        }

        if (request.RemindersEnabled is bool reminders)
        {
            profile.RemindersEnabled = reminders;
        }

        if (firstName is not null || request.Language is not null)
        {
            // Visible here: the profile exists, so the tenant filter shows the customer their own row.
            var self = await db.Users.SingleAsync(row => row.Id == profile.UserId, cancellationToken);
            self.FirstName = firstName ?? self.FirstName;
            self.Language = request.Language ?? self.Language;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await LoadMeAsync(db, user, urls, cancellationToken));
    }

    /// <summary>The active offices linked to the group of a valid signed ref; none without one.</summary>
    private static async Task<Ok<List<CustomerOfficeResponse>>> OfficesAsync(
        string? group, OshpazimDbContext db, GroupRefs groupRefs, CancellationToken cancellationToken)
    {
        if (!groupRefs.TryRead(group, out var groupId))
        {
            return TypedResults.Ok(new List<CustomerOfficeResponse>());
        }

        var offices = await db.GroupOffices.Where(link => link.GroupId == groupId)
            .Join(db.Offices.Where(office => office.Active), link => link.OfficeId, office => office.Id, (_, office) => office)
            .OrderBy(office => office.Name)
            .Select(office => new CustomerOfficeResponse(office.Id, office.Name, office.Address, office.FloorNote, office.DeliveryFee))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(offices);
    }

    /// <summary>The Mini App's <c>requestWriteAccess</c> came back "allowed". Unsigned, so it only sets the customer's own flag.</summary>
    private static async Task<Results<NoContent, ProblemHttpResult>> WriteAccessAsync(
        ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return ProfileRequired();
        }

        profile.CanMessage = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>"Mening ofisim yo'q": the cook gets the customer's name, phone, group and comment through the platform bot.</summary>
    private static async Task<Results<Accepted, ValidationProblem, ProblemHttpResult>> OfficeRequestAsync(
        OfficeRequestBody request, ClaimsPrincipal user, OshpazimDbContext db, GroupRefs groupRefs, PlatformAlerts alerts,
        AfterCommit afterCommit, CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return ProfileRequired();
        }

        var comment = request.Comment?.Trim();
        if (comment is { Length: > MaxOfficeRequestComment })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["comment"] = [$"At most {MaxOfficeRequestComment} characters."] });
        }

        var self = await db.Users.AsNoTracking().Where(row => row.Id == profile.UserId)
            .Select(row => new { row.FirstName, row.Phone })
            .SingleAsync(cancellationToken);
        string? groupTitle = null;
        if (groupRefs.TryRead(request.Group, out var groupId))
        {
            groupTitle = await db.TgGroups.Where(row => row.Id == groupId).Select(row => row.Title).FirstOrDefaultAsync(cancellationToken);
        }

        await alerts.NotifyCookAsync(
            profile.CookId,
            "cook.office_request",
            null,
            cancellationToken,
            ("name", self.FirstName),
            ("phone", self.Phone ?? "—"),
            ("group", groupTitle ?? "—"),
            ("comment", string.IsNullOrEmpty(comment) ? "—" : comment));
        await db.SaveChangesAsync(cancellationToken);
        afterCommit.Run();
        return TypedResults.Accepted((string?)null);
    }

    internal static ProblemHttpResult ProfileRequired() =>
        CookProblems.Conflict("profile_required", "Finish the first entry (phone) first.");

    internal static async Task<CustomerMeResponse> LoadMeAsync(
        OshpazimDbContext db, ClaimsPrincipal user, ImageUrls urls, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var cook = await db.Cooks.AsNoTracking()
            .Select(row => new { row.DisplayName, row.PhotoKey, row.CreditAllowed })
            .SingleAsync(cancellationToken);

        // The session user's own row: readable before they have a profile here, so the tenant filter is bypassed for it alone.
        var self = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.Id == userId)
            .Select(row => new CustomerUserResponse(row.FirstName, row.Phone, row.Language))
            .SingleAsync(cancellationToken);

        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var profileResponse = profile is null ? null : await ProfileResponseAsync(db, profile, cancellationToken);
        var phoneVerified = profile is not null || await PhoneVerifiedHereAsync(db, user, cancellationToken);

        return new CustomerMeResponse(
            new CustomerCookHeader(cook.DisplayName, urls.For(cook.PhotoKey), cook.CreditAllowed),
            self with { Phone = phoneVerified ? self.Phone : null },
            phoneVerified,
            profileResponse,
            CustomerSession.IsPreview(user));
    }

    internal static async Task<CustomerOfficeResponse?> OfficeAsync(OshpazimDbContext db, long? officeId, CancellationToken cancellationToken) =>
        officeId is long id
            ? await db.Offices.AsNoTracking().Where(office => office.Id == id)
                .Select(office => new CustomerOfficeResponse(office.Id, office.Name, office.Address, office.FloorNote, office.DeliveryFee))
                .FirstOrDefaultAsync(cancellationToken)
            : null;

    internal static PaymentCardResponse? Card(string? paymentDetails)
    {
        if (string.IsNullOrEmpty(paymentDetails))
        {
            return null;
        }

        using var json = JsonDocument.Parse(paymentDetails);
        var number = json.RootElement.TryGetProperty("card_number", out var value) ? value.GetString() : null;
        var holder = json.RootElement.TryGetProperty("card_holder", out var name) ? name.GetString() : null;
        return string.IsNullOrEmpty(number) ? null : new PaymentCardResponse(number, holder);
    }

    private static async Task<CustomerProfileResponse> ProfileResponseAsync(
        OshpazimDbContext db, CookCustomer profile, CancellationToken cancellationToken) =>
        new(profile.Id, await OfficeAsync(db, profile.OfficeId, cancellationToken), profile.CanMessage, profile.RemindersEnabled);

    /// <summary>
    /// The user's own contact reached this cook's bot (SPEC: the phone is verified at every cook, before the profile).
    /// <c>phone_verification_requests</c> is a platform table: no tenant clause.
    /// </summary>
    private static Task<bool> PhoneVerifiedHereAsync(OshpazimDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var botId = user.GetBotId();
        return db.PhoneVerificationRequests.AnyAsync(
            request => request.UserId == userId && request.BotId == botId && request.VerifiedAt != null, cancellationToken);
    }

    private static async Task<bool> IsGroupOfficeAsync(
        OshpazimDbContext db, GroupRefs groupRefs, string? group, long officeId, CancellationToken cancellationToken) =>
        groupRefs.TryRead(group, out var groupId)
        && await db.GroupOffices.AnyAsync(
            link => link.GroupId == groupId && link.OfficeId == officeId
                && db.Offices.Any(office => office.Id == officeId && office.Active),
            cancellationToken);
}
