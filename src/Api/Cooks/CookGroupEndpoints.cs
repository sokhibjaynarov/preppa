using Microsoft.AspNetCore.Http.HttpResults;
using System.Security.Claims;
using Preppa.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Domain.Cooks;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Cooks;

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
    List<long> AddressIds);

/// <param name="AddressIds">Addresses linked to the group: its customers choose among them, and only them.</param>
public sealed record GroupSettingsRequest(Language Language, List<long>? AddressIds);

public static class CookGroupEndpoints
{
    /// <summary>
    /// <c>GET /api/cook/groups</c>: the cook's groups, linked first, newest first. <c>PUT /api/cook/groups/{id}</c>:
    /// the group's post language and linked addresses (SPEC "Menyu posti"). Tenant queries: another cook's group is 404,
    /// another cook's address or a personal one a 400.
    /// </summary>
    public static IEndpointRouteBuilder MapCookGroupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/cook/groups").RequireCookTenant();
        group.MapGet("", async (PreppaDbContext db, CancellationToken cancellationToken) =>
            TypedResults.Ok(await LoadAsync(db, groupId: null, cancellationToken)));

        group.MapPut("{id:long}", async Task<Results<Ok<CookGroupResponse>, NotFound, ValidationProblem>> (
            long id, GroupSettingsRequest request, ClaimsPrincipal user, PreppaDbContext db, CancellationToken cancellationToken) =>
        {
            // The group row first (FOR UPDATE, raw SQL carries cook_id): two saves of one group (a double tap, two devices)
            // run one after the other, each reading the links it changes.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM tg_groups WHERE id = {id} AND cook_id = {user.GetCookId()} FOR UPDATE", cancellationToken);
            var tgGroup = await db.TgGroups.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (tgGroup is null)
            {
                return TypedResults.NotFound();
            }

            var addressIds = (request.AddressIds ?? []).Distinct().ToList();
            var known = await CookAddressEndpoints.Shared(db).CountAsync(address => addressIds.Contains(address.Id), cancellationToken);
            if (!Enum.IsDefined(request.Language) || known != addressIds.Count)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    [known != addressIds.Count ? "addressIds" : "language"] = ["Unknown address or language."],
                });
            }

            tgGroup.Language = request.Language;
            var links = await db.GroupAddresses.Where(link => link.GroupId == id).ToListAsync(cancellationToken);
            db.GroupAddresses.RemoveRange(links.Where(link => !addressIds.Contains(link.AddressId)));
            db.GroupAddresses.AddRange(addressIds.Where(addressId => links.All(link => link.AddressId != addressId))
                .Select(addressId => new GroupAddress { CookId = user.GetCookId(), GroupId = id, AddressId = addressId }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TypedResults.Ok((await LoadAsync(db, id, cancellationToken)).Single());
        });

        return endpoints;
    }

    private static async Task<List<CookGroupResponse>> LoadAsync(PreppaDbContext db, long? groupId, CancellationToken cancellationToken)
    {
        var groups = await db.TgGroups.AsNoTracking()
            .Where(group => groupId == null || group.Id == groupId)
            .OrderBy(group => group.BotRemovedAt != null)
            .ThenByDescending(group => group.LinkedAt)
            .ToListAsync(cancellationToken);
        var ids = groups.Select(group => group.Id).ToList();
        var addresses = (await db.GroupAddresses.AsNoTracking().Where(link => ids.Contains(link.GroupId)).ToListAsync(cancellationToken))
            .ToLookup(link => link.GroupId, link => link.AddressId);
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
                addresses[group.Id].Order().ToList()))
            .ToList();
    }
}
