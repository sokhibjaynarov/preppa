using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Oshpazim.Api.Tests;

internal sealed class ApiFactory(string postgresConnectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", postgresConnectionString);
        builder.UseSetting("Telegram:TokenEncryptionKey", TestSettings.TelegramTokenEncryptionKey);
        builder.UseSetting("Telegram:PlatformBotToken", TestSettings.TelegramPlatformBotToken);
    }
}
