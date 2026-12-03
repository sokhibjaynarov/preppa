using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;
using Oshpazim.Infrastructure.Telegram.Auth;
using Oshpazim.Infrastructure.Users;

namespace Oshpazim.Api.Auth;

public sealed record AdminLoginResponse(string Token, DateTimeOffset ExpiresAt, long UserId, string Role);

public static class AdminAuthEndpoints
{
    /// <summary>Any fixed key: serializes the first-owner bootstrap across API instances.</summary>
    private const long BootstrapLockKey = 7_301_001;

    private const int MaxFields = 32;

    /// <summary><c>POST /api/auth/admin</c>: anonymous; the platform bot's Login Widget signature is the credential.</summary>
    public static IEndpointRouteBuilder MapAdminAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/admin", LoginAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task<Results<Ok<AdminLoginResponse>, UnauthorizedHttpResult, ForbidHttpResult, BadRequest>> LoginAsync(
        Dictionary<string, JsonElement>? body,
        OshpazimDbContext db,
        TelegramUserStore users,
        JwtIssuer jwt,
        IOptions<AuthOptions> authOptions,
        IOptions<TelegramOptions> telegramOptions,
        TimeProvider time,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (!TryReadFields(body, out var fields))
        {
            return TypedResults.BadRequest();
        }

        var logger = loggerFactory.CreateLogger("Oshpazim.Api.Auth.AdminLogin");

        var result = LoginWidgetValidator.Validate(
            fields, telegramOptions.Value.PlatformBotToken, time.GetUtcNow(), authOptions.Value.LoginWidgetMaxAge);
        if (!result.IsValid)
        {
            // The reason only goes to the log, and without the hash, the token or any field.
            logger.LogWarning("Admin login rejected: {Failure}.", result.Failure);
            return TypedResults.Unauthorized();
        }

        var widgetUser = result.Value!;
        var admin = await FindAdminAsync(db, widgetUser.Id, cancellationToken);

        if (admin is null && authOptions.Value.BootstrapOwnerTelegramId == widgetUser.Id)
        {
            admin = await BootstrapOwnerAsync(db, users, widgetUser, logger, cancellationToken);
        }

        if (admin is null)
        {
            logger.LogInformation("Admin login refused: the Telegram user is not an admin.");
            return TypedResults.Forbid();
        }

        var role = AdminTokenRevalidation.ToClaim(admin.Role);
        var token = jwt.IssueAdmin(admin.UserId, widgetUser.Id, role);
        return TypedResults.Ok(new AdminLoginResponse(token.Token, token.ExpiresAt, admin.UserId, role));
    }

    /// <summary>Strings as they are, numbers as their JSON text (Telegram signs <c>id</c> and <c>auth_date</c> as text). Nothing else.</summary>
    private static bool TryReadFields(Dictionary<string, JsonElement>? body, out Dictionary<string, string> fields)
    {
        fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (body is null || body.Count == 0 || body.Count > MaxFields)
        {
            return false;
        }

        foreach (var (key, value) in body)
        {
            string? text;
            try
            {
                text = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number => value.GetRawText(),
                    _ => null,
                };
            }
            catch (InvalidOperationException)
            {
                // Invalid UTF-16 in a JSON string (a lone surrogate): malformed input, not a server error.
                return false;
            }
            if (text is null)
            {
                return false;
            }

            fields[key] = text;
        }

        return true;
    }

    private static Task<AdminRef?> FindAdminAsync(OshpazimDbContext db, long telegramUserId, CancellationToken cancellationToken) =>
        db.AdminUsers
            .AsNoTracking()
            .Join(
                db.Users.IgnoreQueryFilters([TenantFilter.Name]).Where(user => user.TelegramUserId == telegramUserId),
                admin => admin.UserId,
                user => user.Id,
                (admin, _) => new AdminRef(admin.UserId, admin.Role))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// SPEC decision 6: the configured Telegram ID becomes the first owner while no owner exists. One transaction
    /// under an advisory lock, so concurrent first logins create one owner and one audit row.
    /// </summary>
    private static async Task<AdminRef?> BootstrapOwnerAsync(
        OshpazimDbContext db,
        TelegramUserStore users,
        TelegramLoginUser widgetUser,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({BootstrapLockKey})", cancellationToken);

        // A concurrent request may have just made this very user the owner.
        var existing = await FindAdminAsync(db, widgetUser.Id, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        if (await db.AdminUsers.AnyAsync(admin => admin.Role == AdminRole.Owner, cancellationToken))
        {
            return null;
        }

        var userId = await users.UpsertAsync(
            new TelegramWebAppUser(widgetUser.Id, widgetUser.FirstName, null, widgetUser.Username, null), cancellationToken);

        var admin = new AdminUser { UserId = userId, Role = AdminRole.Owner };
        db.AdminUsers.Add(admin);
        await db.SaveChangesAsync(cancellationToken);

        db.AuditLog.Add(new AuditLogEntry
        {
            ActorType = AuditActorType.System,
            Action = "admin.bootstrap_owner",
            Entity = "admin_users",
            EntityId = admin.Id.ToString(CultureInfo.InvariantCulture),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogWarning("The first owner was created from Auth:BootstrapOwnerTelegramId (user {UserId}).", userId);
        return new AdminRef(userId, AdminRole.Owner);
    }

    private sealed record AdminRef(long UserId, AdminRole Role);
}
