using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Preppa.Domain.Platform;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram;
using Preppa.Infrastructure.Telegram.Auth;
using Preppa.Infrastructure.Users;

namespace Preppa.Api.Auth;

public sealed record AdminLoginResponse(string Token, DateTimeOffset ExpiresAt, long UserId, string Role);

public static class AdminAuthEndpoints
{
    /// <summary>Any fixed key: serializes the first-owner bootstrap across API instances.</summary>
    private const long BootstrapLockKey = 7_301_001;

    /// <summary>
    /// The fields of the Login Widget and their JSON types in its callback, which the panel posts unchanged
    /// (https://core.telegram.org/widgets/login-legacy, "Receiving authorization data"). A user without a last name, a
    /// username or a photo has no such field.
    /// </summary>
    private static readonly FrozenDictionary<string, JsonValueKind> WidgetFields = new Dictionary<string, JsonValueKind>
    {
        ["id"] = JsonValueKind.Number,
        ["first_name"] = JsonValueKind.String,
        ["last_name"] = JsonValueKind.String,
        ["username"] = JsonValueKind.String,
        ["photo_url"] = JsonValueKind.String,
        ["auth_date"] = JsonValueKind.Number,
        ["hash"] = JsonValueKind.String,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><c>POST /api/auth/admin</c>: anonymous; the platform bot's Login Widget signature is the credential.</summary>
    public static IEndpointRouteBuilder MapAdminAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/admin", LoginAsync).AllowAnonymous().LimitByAddress(AddressLimit.AdminSignIn);
        return endpoints;
    }

    private static async Task<Results<Ok<AdminLoginResponse>, UnauthorizedHttpResult, ForbidHttpResult, BadRequest>> LoginAsync(
        JsonElement body,
        PreppaDbContext db,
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

        var logger = loggerFactory.CreateLogger("Preppa.Api.Auth.AdminLogin");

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

    /// <summary>
    /// Only the widget's own fields, each once and of its own type, as the text Telegram signs (a number as its digits).
    /// Anything else is refused here, before a signature is computed over it.
    /// </summary>
    private static bool TryReadFields(JsonElement body, out Dictionary<string, string> fields)
    {
        fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (body.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            foreach (var property in body.EnumerateObject())
            {
                if (!WidgetFields.TryGetValue(property.Name, out var type)
                    || property.Value.ValueKind != type
                    || TextOf(property.Value) is not { } text
                    || !fields.TryAdd(property.Name, text))
                {
                    return false;
                }
            }
        }
        catch (InvalidOperationException)
        {
            // Invalid UTF-16 in a JSON string (a lone surrogate): malformed input, not a server error.
            return false;
        }

        return fields.Count > 0;
    }

    /// <summary>
    /// Null for a number that is not plain digits, and for text with a line feed: it separates the signed fields, so one
    /// inside a value would let the same signed text be read as other fields.
    /// </summary>
    private static string? TextOf(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            var digits = value.GetRawText();
            return digits.All(char.IsAsciiDigit) ? digits : null;
        }

        var text = value.GetString()!;
        return text.Contains('\n') ? null : text;
    }

    private static Task<AdminRef?> FindAdminAsync(PreppaDbContext db, long telegramUserId, CancellationToken cancellationToken) =>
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
        PreppaDbContext db,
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
