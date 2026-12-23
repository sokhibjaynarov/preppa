using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Platform;
using Preppa.Domain;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Customers;

/// <summary>
/// The customer's first entry and profile (SPEC "Mijoz Mini App'i" 2 and 6, "Mijoz profillari").
/// Onboarding order: the phone is verified through this cook's bot (<c>POST /api/customer/phone</c>, then the contact
/// message at the webhook, which also merges a profile the cook added by phone); only then is the profile created
/// (<c>POST /api/customer/profile</c>); then the address, chosen only among the addresses linked to the group the Mini App
/// was opened from (signed group ref, <see cref="GroupRefs"/>): the cook's other client companies stay hidden.
/// The cook's own "customer view" never creates a profile.
/// </summary>
public static class CustomerProfileEndpoints
{
    public const int MaxFirstName = 64;

    public static IEndpointRouteBuilder MapCustomerProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/customer").RequireCustomerTenant();
        group.MapGet("me", MeAsync);
        group.MapPost("profile", CreateProfileAsync);
        group.MapPatch("profile", PatchProfileAsync);
        group.MapPost("write-access", WriteAccessAsync);
        return endpoints;
    }

    private static async Task<Ok<CustomerMeResponse>> MeAsync(
        ClaimsPrincipal user, PreppaDbContext db, ImageUrls urls, CancellationToken cancellationToken) =>
        TypedResults.Ok(await LoadMeAsync(db, user, urls, cancellationToken));

    /// <summary>
    /// The first entry. The cook may have added this phone by hand after the contact reached the bot: that profile, with its
    /// orders, address and balance, is this customer's, so it is taken over as the contact itself does; only without one is
    /// a new profile created.
    /// </summary>
    private static async Task<Results<Created<CustomerProfileResponse>, Ok<CustomerProfileResponse>, ProblemHttpResult>> CreateProfileAsync(
        ClaimsPrincipal user, PreppaDbContext db, CustomerProfileMerger merger, CancellationToken cancellationToken)
    {
        if (await CustomerSession.ProfileAsync(db, user, cancellationToken) is { } existing)
        {
            return TypedResults.Ok(await ProfileResponseAsync(db, existing, cancellationToken));
        }

        if (await PhoneVerifiedHereAsync(db, user, cancellationToken) is not { } phone)
        {
            return CookProblems.Conflict("phone_not_verified", "Share your phone with the cook's bot first.");
        }

        if (await merger.MergeAsync(user.GetUserId(), phone, user.GetCookId(), cancellationToken, createProfile: true) is not { } merge)
        {
            return CustomerSession.Ended();
        }

        var profile = (await CustomerSession.ProfileAsync(db, user, cancellationToken))!;
        var body = await ProfileResponseAsync(db, profile, cancellationToken);
        return merge.Created ? TypedResults.Created("/api/customer/me", body) : TypedResults.Ok(body);
    }

    private static async Task<Results<Ok<CustomerMeResponse>, ValidationProblem, ProblemHttpResult>> PatchProfileAsync(
        CustomerProfilePatch request, ClaimsPrincipal user, PreppaDbContext db, GroupRefs groupRefs, ImageUrls urls,
        CancellationToken cancellationToken)
    {
        // A name sent while its owner's data is being erased must not come back after it.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ForgottenCustomers.HoldPersonAsync(db, user.GetUserId(), cancellationToken))
        {
            return CustomerSession.Ended();
        }

        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return ProfileRequired();
        }

        var firstName = SingleLine.Of(request.FirstName);
        if (request.FirstName is not null && firstName is not { Length: > 0 and <= MaxFirstName })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["firstName"] = [$"1–{MaxFirstName} characters."] });
        }

        if (request.AddressId is long addressId)
        {
            if (!await MayBeDefaultAsync(db, groupRefs, profile, request.Group, addressId, cancellationToken))
            {
                return CookProblems.BadRequest("address_not_in_group", "Choose your own address or one of the group you came from.");
            }

            profile.DefaultAddressId = addressId;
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
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(await LoadMeAsync(db, user, urls, cancellationToken));
    }

    /// <summary>The Mini App's <c>requestWriteAccess</c> came back "allowed". Unsigned, so it only sets the customer's own flag.</summary>
    private static async Task<Results<NoContent, ProblemHttpResult>> WriteAccessAsync(
        ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken)
    {
        // Only while the profile is still this person's: an erasure moves it to nobody, who is never written to.
        var userId = user.GetUserId();
        var updated = await db.CookCustomers.Where(profile => profile.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(profile => profile.CanMessage, true), cancellationToken);
        return updated == 0 ? ProfileRequired() : TypedResults.NoContent();
    }

    internal static ProblemHttpResult ProfileRequired() =>
        CookProblems.Conflict("profile_required", "Finish the first entry (phone) first.");

    internal static async Task<CustomerMeResponse> LoadMeAsync(
        PreppaDbContext db, ClaimsPrincipal user, ImageUrls urls, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var cook = await db.Cooks.AsNoTracking()
            .Select(row => new { row.DisplayName, row.PhotoKey, row.PaymentDetails })
            .SingleAsync(cancellationToken);

        // The session user's own row: readable before they have a profile here, so the tenant filter is bypassed for it alone.
        var self = await db.Users.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(row => row.Id == userId)
            .Select(row => new CustomerUserResponse(row.FirstName, row.Phone, row.Language))
            .SingleAsync(cancellationToken);

        var botId = user.GetBotId();
        var botUsername = await db.CookBots.AsNoTracking().Where(bot => bot.BotId == botId).Select(bot => bot.Username).FirstOrDefaultAsync(cancellationToken);

        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var profileResponse = profile is null ? null : await ProfileResponseAsync(db, profile, cancellationToken);
        var phoneVerified = profile is not null || await PhoneVerifiedHereAsync(db, user, cancellationToken) is not null;

        return new CustomerMeResponse(
            new CustomerCookHeader(
                cook.DisplayName, urls.For(cook.PhotoKey), botUsername, Card(cook.PaymentDetails),
                CustomerDeliveryTerms.Of(await CustomerAddressView.TermsAsync(db, cancellationToken))),
            self with { Phone = phoneVerified ? self.Phone : null },
            phoneVerified,
            profileResponse,
            CustomerSession.IsPreview(user));
    }

    /// <summary>The profile's default address, while it is active; null otherwise (the customer picks again).</summary>
    internal static async Task<CustomerAddressResponse?> AddressAsync(PreppaDbContext db, long? addressId, CancellationToken cancellationToken)
    {
        if (addressId is not long id
            || await db.Addresses.AsNoTracking().FirstOrDefaultAsync(address => address.Id == id && address.Active, cancellationToken) is not { } address)
        {
            return null;
        }

        return CustomerAddressView.From(address, await CustomerAddressView.TermsAsync(db, cancellationToken), id);
    }

    internal static PaymentCardResponse? Card(string? paymentDetails) =>
        PaymentCard.Parse(paymentDetails) is { } card ? new PaymentCardResponse(card.Number, card.Holder, card.Bank) : null;

    private static async Task<CustomerProfileResponse> ProfileResponseAsync(
        PreppaDbContext db, CookCustomer profile, CancellationToken cancellationToken) =>
        new(
            profile.Id, await AddressAsync(db, profile.DefaultAddressId, cancellationToken), profile.CanMessage, profile.RemindersEnabled);

    /// <summary>
    /// The user's phone once their own contact reached this cook's bot (SPEC: the phone is verified at every cook, before the
    /// profile), else null. <c>phone_verification_requests</c> is a platform table: no tenant clause; the user row is the
    /// session's own, not visible to the tenant filter before the profile exists.
    /// </summary>
    private static Task<string?> PhoneVerifiedHereAsync(PreppaDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        var botId = user.GetBotId();
        return db.Users.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Id == userId && db.PhoneVerificationRequests.Any(
                request => request.UserId == userId && request.BotId == botId && request.VerifiedAt != null))
            .Select(row => row.Phone)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The customer's own active personal address, or an active shared one linked to the signed group.</summary>
    private static async Task<bool> MayBeDefaultAsync(
        PreppaDbContext db, GroupRefs groupRefs, CookCustomer profile, string? group, long addressId, CancellationToken cancellationToken)
    {
        if (await db.Addresses.AnyAsync(
                address => address.Id == addressId && address.Active && address.Kind == AddressKind.Personal && address.CookCustomerId == profile.Id,
                cancellationToken))
        {
            return true;
        }

        return (await CustomerAddressView.GroupSharedIdsAsync(db, groupRefs, group, cancellationToken)).Contains(addressId);
    }
}
