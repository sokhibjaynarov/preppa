#:project ../../src/Infrastructure/Oshpazim.Infrastructure.csproj
#:property PublishAot=false

// Dev only. Registers a real BotFather test bot as a cook's bot in the LOCAL database, without the managed bot
// flow (step 4), so the Mini App login and the phone webhook can be checked by hand with an ordinary bot.
// Since step 4 the platform bot cannot double as a cook bot (its /tg/<id> webhook is the platform's): use a
// second BotFather bot.
// Run from the repository root:
//   dotnet run tools/dev-seed/seed-cook-bot.cs -- --bot-token <second bot token> [--env-file deploy/.env]
//       [--bot-username <name>] [--owner-telegram-id <id>] [--phone-customer <phone>] [--webhook-url https://<api tunnel>]
// Without --env-file it uses src/Api/appsettings.Development.json (the API run with `dotnet run --project src/Api`).
// With --env-file (the docker compose stack) it takes the encryption key from TELEGRAM_TOKEN_ENCRYPTION_KEY, so
// the compose API can decrypt the token.
// The bot is left for the API to set up (profile, commands, Mini App button, and the webhook when
// Telegram:WebhookBaseUrl is set). --webhook-url calls setWebhook for <url>/tg/<bot id> right away instead.
// The bot username is read from Telegram (getMe) when not given. The token is never printed.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Oshpazim.Infrastructure.Telegram;

var options = ParseArgs(args);
if (options is null)
{
    Console.Error.WriteLine(
        "Usage: dotnet run tools/dev-seed/seed-cook-bot.cs -- --bot-token <second bot token> [--env-file deploy/.env] "
        + "[--bot-username <name>] [--owner-telegram-id <id>] [--phone-customer <phone>] [--webhook-url <https url>]");
    return 2;
}

var settingsPath = Path.Combine(Directory.GetCurrentDirectory(), "src", "Api", "appsettings.Development.json");
if (!File.Exists(settingsPath))
{
    Console.Error.WriteLine($"Run this from the repository root: {settingsPath} not found.");
    return 2;
}

var envFile = options.EnvFile is null ? new Dictionary<string, string>() : ReadEnvFile(options.EnvFile);
var botToken = options.BotToken;
if (string.IsNullOrWhiteSpace(botToken) || !long.TryParse(botToken.Split(':')[0], out var botId) || botId <= 0)
{
    Console.Error.WriteLine("No BotFather token (<bot id>:<secret>): pass --bot-token of a second test bot.");
    return 2;
}

if (envFile.TryGetValue("TELEGRAM_PLATFORM_BOT_TOKEN", out var platformToken)
    && platformToken.Split(':')[0] == botToken.Split(':')[0])
{
    Console.Error.WriteLine("--bot-token is the platform bot: since step 4 it cannot be a cook bot. Use a second test bot.");
    return 2;
}

var overrides = new Dictionary<string, string?> { ["Telegram:PlatformBotToken"] = botToken };
if (options.EnvFile is not null)
{
    if (!envFile.TryGetValue("TELEGRAM_TOKEN_ENCRYPTION_KEY", out var key) || string.IsNullOrWhiteSpace(key))
    {
        Console.Error.WriteLine($"TELEGRAM_TOKEN_ENCRYPTION_KEY is missing in {options.EnvFile}.");
        return 2;
    }

    overrides["Telegram:TokenEncryptionKey"] = key;
}

using var telegram = new HttpClient { BaseAddress = new Uri($"https://api.telegram.org/bot{botToken}/") };
var botUsername = options.BotUsername;
if (botUsername is null)
{
    using var me = JsonDocument.Parse(await telegram.GetStringAsync("getMe"));
    botUsername = me.RootElement.GetProperty("result").GetProperty("username").GetString()!;
}

var configuration = new ConfigurationBuilder()
    .AddJsonFile(settingsPath)
    .AddEnvironmentVariables()
    .AddInMemoryCollection(overrides)
    .Build();

await using var services = new ServiceCollection()
    .AddSingleton<IConfiguration>(configuration)
    .AddInfrastructure()
    .BuildServiceProvider();

// No tenant is set in this scope: like other platform code it reads across cooks explicitly.
await using var scope = services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
var protector = scope.ServiceProvider.GetRequiredService<IBotTokenProtector>();

// A fake owner id keeps the tester a pure customer; pass your own id to also get the cook role.
var ownerTelegramId = options.OwnerTelegramId ?? 1;
var owner = await db.Users.IgnoreQueryFilters([TenantFilter.Name])
    .SingleOrDefaultAsync(user => user.TelegramUserId == ownerTelegramId);
if (owner is null)
{
    owner = new User { TelegramUserId = ownerTelegramId, FirstName = "Test oshpaz" };
    db.Users.Add(owner);
    await db.SaveChangesAsync();
}

var bot = await db.CookBots.IgnoreQueryFilters([TenantFilter.Name]).SingleOrDefaultAsync(row => row.BotId == botId);
if (bot is null)
{
    var cook = new Cook { OwnerUserId = owner.Id, DisplayName = $"Test oshpaz ({botUsername})" };
    db.Cooks.Add(cook);
    await db.SaveChangesAsync();

    bot = new CookBot
    {
        CookId = cook.Id,
        BotId = botId,
        Username = botUsername,
        TokenEncrypted = protector.Protect(botId, botToken),
        WebhookSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
        ProfileSyncedAt = null,
    };
    db.CookBots.Add(bot);
}
else
{
    bot.Username = botUsername;
    bot.TokenEncrypted = protector.Protect(botId, botToken);
    bot.Status = CookBotStatus.Active;

    // The API's provisioning worker sets the bot up again.
    bot.ProfileSyncedAt = null;
}

await db.SaveChangesAsync();

string? phoneCustomer = null;
if (options.PhoneCustomer is not null)
{
    if (!PhoneNumber.TryNormalize(options.PhoneCustomer, out phoneCustomer))
    {
        Console.Error.WriteLine("--phone-customer is not a valid phone number.");
        return 2;
    }

    var user = new User { TelegramUserId = null, FirstName = "Telefon mijoz", Phone = phoneCustomer };
    db.CookCustomers.Add(new CookCustomer { CookId = bot.CookId, User = user });
    await db.SaveChangesAsync();
}

if (options.WebhookUrl is not null)
{
    var url = $"{options.WebhookUrl.TrimEnd('/')}/tg/{botId}";
    using var response = await telegram.PostAsync("setWebhook", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["url"] = url,
        ["secret_token"] = bot.WebhookSecret,
    }));
    using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    Console.WriteLine(result.RootElement.GetProperty("ok").GetBoolean()
        ? $"webhook:        {url}"
        : $"setWebhook failed: {result.RootElement.GetProperty("description").GetString()}");
}

Console.WriteLine($"bot:            @{botUsername}");
Console.WriteLine($"cook_id:        {bot.CookId}");
Console.WriteLine($"bot_id:         {botId}");
Console.WriteLine($"webhook_secret: {bot.WebhookSecret}");
if (phoneCustomer is not null)
{
    Console.WriteLine($"phone customer: {phoneCustomer} (no Telegram id) added to cook {bot.CookId}");
}

return 0;

static SeedOptions? ParseArgs(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 0; i + 1 < args.Length; i += 2)
    {
        values[args[i]] = args[i + 1];
    }

    if (!values.ContainsKey("--bot-token") && !values.ContainsKey("--env-file"))
    {
        return null;
    }

    long? owner = values.TryGetValue("--owner-telegram-id", out var ownerText) && long.TryParse(ownerText, out var id)
        ? id
        : null;
    return new SeedOptions
    {
        EnvFile = values.GetValueOrDefault("--env-file"),
        BotToken = values.GetValueOrDefault("--bot-token"),
        BotUsername = values.GetValueOrDefault("--bot-username")?.TrimStart('@'),
        OwnerTelegramId = owner,
        PhoneCustomer = values.GetValueOrDefault("--phone-customer"),
        WebhookUrl = values.GetValueOrDefault("--webhook-url"),
    };
}

static Dictionary<string, string> ReadEnvFile(string path)
{
    var values = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var line in File.ReadAllLines(path))
    {
        var trimmed = line.Trim();
        var eq = trimmed.IndexOf('=');
        if (trimmed.Length == 0 || trimmed.StartsWith('#') || eq <= 0)
        {
            continue;
        }

        values[trimmed[..eq].Trim()] = trimmed[(eq + 1)..].Trim().Trim('"');
    }

    return values;
}

// A class, not a record: a generated ToString must never print the token.
internal sealed class SeedOptions
{
    public string? EnvFile { get; init; }

    public string? BotToken { get; init; }

    public string? BotUsername { get; init; }

    public long? OwnerTelegramId { get; init; }

    public string? PhoneCustomer { get; init; }

    public string? WebhookUrl { get; init; }
}
