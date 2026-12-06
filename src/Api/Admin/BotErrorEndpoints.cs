using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Admin;

public sealed record BotErrorQuery(long? CookId, long? BotId, int? ErrorCode, string? From, string? To, int? Page);

public sealed record BotErrorDto(
    DateTimeOffset CreatedAt,
    long? CookId,
    string? CookName,
    long BotId,
    long? ChatId,
    string Method,
    int? ErrorCode,
    string? Description);

public sealed record BotErrorPage(IReadOnlyList<BotErrorDto> Items, int Total);

/// <summary>
/// The failed Telegram calls (<c>bot_errors</c>) for the cook card's "Xatolar" tab and the monitoring page: newest
/// first, 50 per page. <c>from</c>/<c>to</c> are inclusive Tashkent dates. Support reads too.
/// </summary>
public static class BotErrorEndpoints
{
    public const int PageSize = 50;

    private static readonly string[] Filters = [TenantFilter.Name];

    public static IEndpointRouteBuilder MapBotErrorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/admin").RequireAuthorization(Policies.Admin).MapGet("bot-errors", ListAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<BotErrorPage>, ValidationProblem>> ListAsync(
        [AsParameters] BotErrorQuery query, OshpazimDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var from = ParseDate(query.From, "from", errors);
        var to = ParseDate(query.To, "to", errors);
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

        var rows = db.BotErrors.IgnoreQueryFilters(Filters).AsNoTracking().AsQueryable();
        if (query.CookId is { } cookId)
        {
            rows = rows.Where(row => row.CookId == cookId);
        }

        if (query.BotId is { } botId)
        {
            rows = rows.Where(row => row.BotId == botId);
        }

        if (query.ErrorCode is { } code)
        {
            rows = rows.Where(row => row.ErrorCode == code);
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
        var items = await rows
            .OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
            .Skip(skip).Take(PageSize)
            .Select(row => new BotErrorDto(
                row.CreatedAt,
                row.CookId,
                db.Cooks.IgnoreQueryFilters(Filters).Where(cook => cook.Id == row.CookId).Select(cook => cook.DisplayName).FirstOrDefault(),
                row.BotId,
                row.ChatId,
                row.Method,
                row.ErrorCode,
                row.Description))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new BotErrorPage(items, total));
    }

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
