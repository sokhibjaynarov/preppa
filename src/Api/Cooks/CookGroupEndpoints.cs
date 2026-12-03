using Microsoft.AspNetCore.Http.HttpResults;
using System.Security.Claims;
using Oshpazim.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Auth;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Cooks;

/// <param name="Linked">False after the bot was removed from the group (<see cref="BotRemovedAt"/> is set).</param>
public sealed record CookGroupResponse(
    long Id,
    long ChatId,
    string Title,
    int? MemberCount,
    GroupBotStatus BotStatus,
    bool Linked,
    DateTimeOffset LinkedAt,
    DateTimeOffset? BotRemovedAt,
    Language Language,
    List<long> OfficeIds);

/// <param name="OfficeIds">Offices linked to the group: its menu post shows their bonus progress, and only theirs.</param>
public sealed record GroupSettingsRequest(Language Language, List<long>? OfficeIds);

public static class CookGroupEndpoints
{
    /// <summary>
    /// <c>GET /api/cook/groups</c>: the cook's groups, linked first, newest first. <c>PUT /api/cook/groups/{id}</c>:
    /// the group's post language and linked offices (SPEC "Menyu posti"). Tenant queries: another cook's group is 404,
    /// another cook's office a 400.
    /// </summary>
    public static IEndpointRouteBuilder MapCookGroupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/groups").RequireCookTenant();
        group.MapGet("", async (OshpazimDbContext db, CancellationToken cancellationToken) =>
            TypedResults.Ok(await LoadAsync(db, groupId: null, cancellationToken)));

        group.MapPut("{id:long}", async Task<Results<Ok<CookGroupResponse>, NotFound, ValidationProblem>> (
            long id, GroupSettingsRequest request, ClaimsPrincipal user, OshpazimDbContext db, CancellationToken cancellationToken) =>
        {
            var tgGroup = await db.TgGroups.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (tgGroup is null)
            {
                return TypedResults.NotFound();
            }

            var officeIds = (request.OfficeIds ?? []).Distinct().ToList();
            var known = await db.Offices.CountAsync(office => officeIds.Contains(office.Id), cancellationToken);
            if (!Enum.IsDefined(request.Language) || known != officeIds.Count)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    [known != officeIds.Count ? "officeIds" : "language"] = ["Unknown office or language."],
                });
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            tgGroup.Language = request.Language;
            var links = await db.GroupOffices.Where(link => link.GroupId == id).ToListAsync(cancellationToken);
            db.GroupOffices.RemoveRange(links.Where(link => !officeIds.Contains(link.OfficeId)));
            db.GroupOffices.AddRange(officeIds.Where(officeId => links.All(link => link.OfficeId != officeId))
                .Select(officeId => new GroupOffice { CookId = user.GetCookId(), GroupId = id, OfficeId = officeId }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok((await LoadAsync(db, id, cancellationToken)).Single());
        });

        return endpoints;
    }

    private static async Task<List<CookGroupResponse>> LoadAsync(OshpazimDbContext db, long? groupId, CancellationToken cancellationToken)
    {
        var groups = await db.TgGroups.AsNoTracking()
            .Where(group => groupId == null || group.Id == groupId)
            .OrderBy(group => group.BotRemovedAt != null)
            .ThenByDescending(group => group.LinkedAt)
            .ToListAsync(cancellationToken);
        var ids = groups.Select(group => group.Id).ToList();
        var offices = (await db.GroupOffices.AsNoTracking().Where(link => ids.Contains(link.GroupId)).ToListAsync(cancellationToken))
            .ToLookup(link => link.GroupId, link => link.OfficeId);
        return groups.Select(group => new CookGroupResponse(
                group.Id,
                group.ChatId,
                group.Title,
                group.MemberCount,
                group.BotStatus,
                group.BotRemovedAt == null,
                group.LinkedAt,
                group.BotRemovedAt,
                group.Language,
                offices[group.Id].Order().ToList()))
            .ToList();
    }
}
