using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The cook's group link (SPEC "Guruhga ulash"): <c>t.me/&lt;bot&gt;?startgroup=g_&lt;token&gt;</c>. One active token
/// per cook, used for any number of groups until the cook revokes it. Reads across cooks explicitly (platform code
/// and the cook's own endpoints both pass the cook id).
/// </summary>
public sealed class GroupLinks(OshpazimDbContext db, TimeProvider time)
{
    public const string PayloadPrefix = "g_";

    private const int TokenBytes = 16;

    /// <summary>The cook's active token, created on first use.</summary>
    public async Task<string> ActiveTokenAsync(long cookId, CancellationToken cancellationToken)
    {
        // Serializes the first use: two calls never create two active tokens.
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        var active = await db.GroupLinkTokens
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(token => token.CookId == cookId && token.RevokedAt == null)
            .OrderByDescending(token => token.Id)
            .Select(token => token.Token)
            .FirstOrDefaultAsync(cancellationToken);
        return active ?? await CreateAsync(cookId, cancellationToken);
    }

    /// <summary>Revokes the active token (groups already linked stay linked) and returns a new one.</summary>
    public async Task<string> RotateAsync(long cookId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT id FROM cooks WHERE id = {cookId} FOR UPDATE", cancellationToken);
        var now = time.GetUtcNow();
        await db.GroupLinkTokens
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(token => token.CookId == cookId && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), cancellationToken);
        return await CreateAsync(cookId, cancellationToken);
    }

    /// <summary>The cook a <c>g_</c> payload belongs to, or null when the token is unknown or revoked.</summary>
    public Task<long?> CookOfAsync(string payload, CancellationToken cancellationToken)
    {
        var token = payload.StartsWith(PayloadPrefix, StringComparison.Ordinal) ? payload[PayloadPrefix.Length..] : null;
        return db.GroupLinkTokens
            .IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Token == token && row.RevokedAt == null)
            .Select(row => (long?)row.CookId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public static string Link(string botUsername, string token) => $"https://t.me/{botUsername}?startgroup={PayloadPrefix}{token}";

    private async Task<string> CreateAsync(long cookId, CancellationToken cancellationToken)
    {
        var row = new GroupLinkToken
        {
            CookId = cookId,
            Token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes)),
            CreatedAt = time.GetUtcNow(),
        };
        db.GroupLinkTokens.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return row.Token;
    }
}
