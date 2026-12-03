using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Infrastructure.Persistence;

namespace Oshpazim.Api.Tests.Auth;

public sealed class SecretLeakTests(ApiPostgresFixture fixture)
{
    [Fact]
    public async Task LoginAttempts_NeverLogOrReturnBotTokenOrInitData()
    {
        // Own host on the shared database: other tests' logs do not mix in, and Trace shows everything.
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory(fixture.ConnectionString, null, builder => builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(logs);
            // A provider-specific rule beats the provider-agnostic ones in appsettings.json (Default=Information).
            logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
        }));

        var good = await ApiSeed.SeedCookAsync(factory.Services);
        var other = await ApiSeed.SeedCookAsync(factory.Services);
        var corrupt = await ApiSeed.SeedCookAsync(factory.Services);
        await CorruptTokenAsync(factory.Services, corrupt.BotId);

        var telegramId = ApiSeed.NextTelegramId();
        var validInitData = MiniAppLoginTests.SignedInitData(good.BotToken, telegramId);
        var attempts = new (long BotId, string InitData)[]
        {
            (good.BotId, validInitData),
            (good.BotId, validInitData.Replace("hash=", "hash=0", StringComparison.Ordinal)),
            (good.BotId, MiniAppLoginTests.SignedInitData(other.BotToken, telegramId)),
            (good.BotId, MiniAppLoginTests.SignedInitData(good.BotToken, telegramId, authDate: DateTimeOffset.UtcNow.AddDays(-3))),
            (corrupt.BotId, MiniAppLoginTests.SignedInitData(corrupt.BotToken, telegramId)),
            (123, validInitData),
            (good.BotId, "garbage"),
        };

        var client = factory.CreateClient();
        var bodies = new List<string>();
        foreach (var (botId, initData) in attempts)
        {
            var response = await client.PostAsJsonAsync("/api/auth/miniapp", new { botId, initData }, TestContext.Current.CancellationToken);
            bodies.Add(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        // The one JWT the API handed out: it must not be logged either.
        var jwt = JsonDocument.Parse(bodies[0]).RootElement.GetProperty("token").GetString()!;
        var secrets = new[] { good.BotToken, other.BotToken, corrupt.BotToken, TestSettings.TelegramPlatformBotToken, TestSettings.JwtSigningKey, jwt }
            .Concat(attempts.Select(attempt => attempt.InitData))
            .Concat(attempts.Select(attempt => HashOf(attempt.InitData)).Where(hash => hash.Length > 0))
            .ToArray();

        var entries = logs.Entries;
        // The capture setup must really reach Debug and Trace, or "nothing leaked" proves little.
        Assert.Contains(entries, entry => entry.StartsWith("[Debug]", StringComparison.Ordinal) || entry.StartsWith("[Trace]", StringComparison.Ordinal));
Assert.Contains(entries, entry => entry.Contains("Mini App login rejected", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Contains("cannot be decrypted", StringComparison.Ordinal));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }

        // Responses: only the first (successful) one has a body worth checking for the same secrets, minus its own JWT.
        foreach (var body in bodies)
        {
            foreach (var secret in secrets.Where(secret => secret != jwt))
            {
                Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
            }
        }
    }

    private static string HashOf(string initData)
    {
        const string marker = "hash=";
        var index = initData.IndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? "" : initData[(index + marker.Length)..].Split('&')[0];
    }

    private static async Task CorruptTokenAsync(IServiceProvider services, long botId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
        await db.Database.ExecuteSqlAsync($"UPDATE cook_bots SET token_encrypted = '\\x0102030405'::bytea WHERE bot_id = {botId}");
    }
}
