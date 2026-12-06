using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

public sealed record AuditQuery(long? CookId, long? ActorUserId, string? ActorType, string? Action, string? From, string? To, int? Page);

public sealed record AuditItemDto(
    long Id,
    DateTimeOffset CreatedAt,
    string ActorType,
    string? ActorName,
    string? CourierName,
    long? CookId,
    string? CookName,
    bool Impersonating,
    string Action,
    string? Entity,
    string? EntityId,
    string? Reason,
    JsonNode? Before,
    JsonNode? After);

public sealed record AuditPage(IReadOnlyList<AuditItemDto> Items, int Total);

/// <summary>
/// The audit log for the cook card's "Audit" tab and the "Audit log" page, newest first, 50 per page. Support never
/// sees billing rows (<c>invoice.</c>, <c>plan.</c>, <c>billing.</c>) and gets phone-like values in before/after masked.
/// </summary>
public static partial class AuditEndpoints
{
    public const int PageSize = 50;

    private static readonly string[] Filters = [TenantFilter.Name];

    private static readonly Dictionary<string, AuditActorType> ActorTypes = Enum.GetValues<AuditActorType>()
        .ToDictionary(type => type.ToString().ToLowerInvariant());

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin).MapGet("audit", ListAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<AuditPage>, ValidationProblem>> ListAsync(
        [AsParameters] AuditQuery query, System.Security.Claims.ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var from = ParseDate(query.From, "from", errors);
        var to = ParseDate(query.To, "to", errors);
        AuditActorType? actorType = null;
        if (!string.IsNullOrEmpty(query.ActorType))
        {
            if (ActorTypes.TryGetValue(query.ActorType, out var parsed))
            {
                actorType = parsed;
            }
            else
            {
                errors["actorType"] = [$"actorType must be one of: {string.Join(", ", ActorTypes.Keys)}."];
            }
        }

        if (query.Page is < 1)
        {
            errors["page"] = ["page must be 1 or more."];
        }

        if (from is { } f && to is { } t && f > t)
        {
            errors["to"] = ["to must not be before from."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var isOwner = PhoneMask.IsOwner(user);
        var rows = db.AuditLog.IgnoreQueryFilters(Filters).AsNoTracking().AsQueryable();
        if (!isOwner)
        {
            rows = rows.Where(row => !row.Action.StartsWith("invoice.") && !row.Action.StartsWith("plan.") && !row.Action.StartsWith("billing."));
        }

        if (query.CookId is { } cookId)
        {
            rows = rows.Where(row => row.CookId == cookId);
        }

        if (query.ActorUserId is { } actorUserId)
        {
            rows = rows.Where(row => row.ActorUserId == actorUserId);
        }

        if (actorType is { } type)
        {
            rows = rows.Where(row => row.ActorType == type);
        }

        if (!string.IsNullOrEmpty(query.Action))
        {
            var action = query.Action;
            rows = rows.Where(row => row.Action == action);
        }

        if (from is { } start)
        {
            var instant = TashkentTime.At(start, TimeOnly.MinValue);
            rows = rows.Where(row => row.CreatedAt >= instant);
        }

        if (to is { } end)
        {
            var instant = TashkentTime.At(end.AddDays(1), TimeOnly.MinValue);
            rows = rows.Where(row => row.CreatedAt < instant);
        }

        var total = await rows.CountAsync(cancellationToken);
        var skip = (int)Math.Min((long)((query.Page ?? 1) - 1) * PageSize, int.MaxValue);
        var users = db.Users.IgnoreQueryFilters(Filters);
        var cooks = db.Cooks.IgnoreQueryFilters(Filters);
        var links = db.CourierLinks.IgnoreQueryFilters(Filters);
        var raw = await rows
            .OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
            .Skip(skip).Take(PageSize)
            .Select(row => new
            {
                row.Id,
                row.CreatedAt,
                row.ActorType,
                ActorName = row.ActorType == AuditActorType.Courier || row.ActorType == AuditActorType.System
                    ? null
                    : users.Where(u => u.Id == row.ActorUserId).Select(u => u.FirstName).FirstOrDefault(),
                CourierName = row.ActorType == AuditActorType.Courier
                    ? links.Where(link => link.Id == row.CourierLinkId).Select(link => link.CourierName).FirstOrDefault()
                    : null,
                row.CookId,
                CookName = cooks.Where(cook => cook.Id == row.CookId).Select(cook => cook.DisplayName).FirstOrDefault(),
                Impersonating = row.ImpersonatingCookId != null,
                row.Action,
                row.Entity,
                row.EntityId,
                row.Reason,
                row.Before,
                row.After,
            })
            .ToListAsync(cancellationToken);

        var items = raw.Select(row => new AuditItemDto(
            row.Id,
            row.CreatedAt,
            row.ActorType.ToString().ToLowerInvariant(),
            row.ActorName,
            row.CourierName,
            row.CookId,
            row.CookName,
            row.Impersonating,
            row.Action,
            row.Entity,
            row.EntityId,
            isOwner ? row.Reason : MaskPhonesInText(row.Reason),
            ToJson(row.Before, isOwner, row.Action),
            ToJson(row.After, isOwner, row.Action))).ToList();
        return TypedResults.Ok(new AuditPage(items, total));
    }

    private static JsonNode? ToJson(string? json, bool isOwner, string action)
    {
        if (json is null)
        {
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return JsonValue.Create(json);
        }

        if (isOwner)
        {
            return node;
        }

        // An automatic status change carries the billing event behind it (invoice paid, cancelled, overdue) as its reason.
        if (action == "cook.status_auto" && node is JsonObject obj)
        {
            obj.Remove("reason");
        }

        return MaskPhones(node);
    }

    /// <summary>
    /// Masks phone-like strings in place. Only a replaced value is written back: a node handed back to its own array
    /// still has that array as its parent and throws (a courier's <c>order_ids</c>, step 13).
    /// </summary>
    private static JsonNode? MaskPhones(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(pair => pair.Key).ToList())
                {
                    var value = obj[key];
                    var masked = MaskPhones(value);
                    if (!ReferenceEquals(masked, value))
                    {
                        obj[key] = masked;
                    }
                }

                return obj;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    var value = array[i];
                    var masked = MaskPhones(value);
                    if (!ReferenceEquals(masked, value))
                    {
                        array[i] = masked;
                    }
                }

                return array;
            case JsonValue value when value.TryGetValue<string>(out var text):
                var inText = MaskPhonesInText(text);
                return ReferenceEquals(inText, text) ? node : JsonValue.Create(inText);
            case JsonValue value when value.GetValueKind() == JsonValueKind.Number && IsPhoneNumberValue(value.ToJsonString()):
                return JsonValue.Create(PhoneMask.Mask("+" + value.ToJsonString()));
            default:
                return node;
        }
    }

    /// <summary>
    /// Phone-like runs inside free text (a reason, a note): digits with spaces, <c>-</c> or brackets between them. A run
    /// counts as a phone when it says it is international (<c>+</c> or <c>00</c>), or has the 9 digits of a local Uzbek
    /// number or the 12 of one with 998; dates (<c>2026-12-05</c>), amounts and ids do not. Returns the same string when
    /// nothing was masked.
    /// </summary>
    internal static string? MaskPhonesInText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var changed = false;
        string result;
        try
        {
            result = PhoneRun().Replace(text, match =>
            {
                var masked = MaskRun(match.Value);
                changed |= !ReferenceEquals(masked, match.Value);
                return masked;
            });
        }
        catch (RegexMatchTimeoutException)
        {
            // Never show what could not be checked: every digit hidden.
            return new string([.. text.Select(c => char.IsAsciiDigit(c) ? '*' : c)]);
        }

        return changed ? result : text;
    }

    private static string MaskRun(string run)
    {
        var international = run.StartsWith('+') || run.StartsWith("00", StringComparison.Ordinal);
        var digits = run.Count(char.IsAsciiDigit) - (run.StartsWith("00", StringComparison.Ordinal) ? 2 : 0);
        var phoneShaped = international ? digits >= 9 : digits == 9 || (digits == 12 && run.StartsWith("998", StringComparison.Ordinal));
        return phoneShaped && PhoneNumber.TryNormalize(run, out var e164) ? PhoneMask.Mask(e164) : run;
    }

    /// <summary>A JSON number that is a whole Uzbek phone (12 digits, 998…): amounts, ids and Telegram ids are not.</summary>
    private static bool IsPhoneNumberValue(string raw) =>
        raw.Length == 12 && raw.StartsWith("998", StringComparison.Ordinal) && raw.All(char.IsAsciiDigit);

    [GeneratedRegex(@"(?<![\d+])(?:\+|00)?\d(?:[\d \-()]*\d)?(?!\d)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex PhoneRun();

    private static DateOnly? ParseDate(string? value, string name, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            // Local midnights of the first and last day must stay representable as UTC instants (and one day past the last).
            if (date.Year is >= 2000 and <= 2999)
            {
                return date;
            }

            errors[name] = [$"{name} must be a date between 2000-01-01 and 2999-12-31."];
            return null;
        }

        errors[name] = [$"{name} must be a date like 2026-12-31."];
        return null;
    }
}
