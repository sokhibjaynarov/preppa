using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Oshpazim.Api.Tests;

/// <summary>
/// Test host with the settings startup validation requires. <paramref name="overrides"/> are applied last,
/// so a test can replace any of them (or add others).
/// </summary>
public sealed class ApiFactory(
    string postgresConnectionString,
    IReadOnlyDictionary<string, string?>? overrides = null,
    Action<IWebHostBuilder>? configure = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", postgresConnectionString);
        builder.UseSetting("Telegram:TokenEncryptionKey", TestSettings.TelegramTokenEncryptionKey);
        builder.UseSetting("Telegram:PlatformBotToken", TestSettings.TelegramPlatformBotToken);
        builder.UseSetting("Auth:JwtSigningKey", TestSettings.JwtSigningKey);

        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        configure?.Invoke(builder);
    }
}
