using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Telegram;

namespace Oshpazim.Api.Tests.Seed;

public sealed record SeededCook(long CookId, long OwnerUserId, long OwnerTelegramId, long BotId, string BotToken);

public sealed record SeededAdmin(long UserId, long TelegramId);

/// <summary>
/// Rows for API tests, inserted through a context with no tenant. Telegram ids, bot ids and tokens are unique
/// per call, so tests can seed into the shared database in parallel.
/// </summary>
public static class ApiSeed
{
    private static long _nextTelegramId = 7_000_000;
    private static long _nextBotId = 8_000_000;

    public static long NextTelegramId() => Interlocked.Increment(ref _nextTelegramId);

    /// <summary>A Telegram-shaped token (<c>&lt;bot id&gt;:&lt;secret&gt;</c>) unique to one bot.</summary>
    public static string NewBotToken(long botId) => $"{botId}:{Guid.NewGuid():N}";

    public static async Task<SeededCook> SeedCookAsync(
        IServiceProvider services,
        string? botToken = null,
        CookBotStatus status = CookBotStatus.Active)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<IBotTokenProtector>();

        var botId = Interlocked.Increment(ref _nextBotId);
        var token = botToken ?? NewBotToken(botId);
        var telegramId = NextTelegramId();

        var owner = new User { TelegramUserId = telegramId, FirstName = "Owner" };
        var cook = new Cook { DisplayName = "Cook " + botId, Owner = owner };
        db.Add(cook);
        await db.SaveChangesAsync();

        db.CookBots.Add(new CookBot
        {
            CookId = cook.Id,
            BotId = botId,
            Username = $"cook_{botId}_bot",
            TokenEncrypted = protector.Protect(botId, token),
            WebhookSecret = Guid.NewGuid().ToString("N"),
            Status = status,
        });
        await db.SaveChangesAsync();

        return new SeededCook(cook.Id, owner.Id, telegramId, botId, token);
    }

    /// <summary>A user with an <c>admin_users</c> row of the given role.</summary>
    public static async Task<SeededAdmin> SeedAdminAsync(IServiceProvider services, AdminRole role)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();

        var telegramId = NextTelegramId();
        var user = new User { TelegramUserId = telegramId, FirstName = "Admin" };
        db.AdminUsers.Add(new AdminUser { User = user, Role = role });
        await db.SaveChangesAsync();

        return new SeededAdmin(user.Id, telegramId);
    }
}
