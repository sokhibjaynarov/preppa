using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Telegram.Bot;

namespace Preppa.Infrastructure.Telegram.Bots;

/// <summary>
/// Facts about the platform bot: its id, its webhook secret and (from <c>getMe</c>, cached) its username.
/// </summary>
public sealed class PlatformBot
{
    private readonly BotClients _clients;
    private readonly BotGateway _gateway;
    private readonly SemaphoreSlim _usernameLock = new(1, 1);
    private string? _username;

    public PlatformBot(BotClients clients, BotGateway gateway, IOptions<TelegramOptions> options)
    {
        _clients = clients;
        _gateway = gateway;
        WebhookSecret = DeriveWebhookSecret(options.Value.TokenEncryptionKey, clients.PlatformBotId);
    }

    public long Id => _clients.PlatformBotId;

    public BotTarget Target => _clients.PlatformTarget;

    /// <summary>
    /// The platform bot's <c>secret_token</c>: HMAC-SHA256 over <c>platform-webhook:&lt;botId&gt;</c> with the token
    /// encryption key, base64url without padding (43 characters, all allowed by <c>setWebhook</c>). Stable across
    /// restarts without another secret to configure.
    /// </summary>
    public string WebhookSecret { get; }

    /// <summary>
    /// Keeps the username another <c>getMe</c> told (the set-up on start), so nothing asks again: least of all a webhook
    /// handler inside its transaction.
    /// </summary>
    public void Remember(string? username)
    {
        if (!string.IsNullOrEmpty(username))
        {
            _username = username;
        }
    }

    /// <summary>The platform bot's username (without <c>@</c>), read once with <c>getMe</c>.</summary>
    public async ValueTask<string> GetUsernameAsync(CancellationToken cancellationToken)
    {
        if (_username is { } known)
        {
            return known;
        }

        await _usernameLock.WaitAsync(cancellationToken);
        try
        {
            if (_username is null)
            {
                var me = await _gateway.CallAsync(
                    Target, chatId: null, "getMe", (client, token) => client.GetMe(token), cancellationToken);
                _username = me.Username
                    ?? throw new InvalidOperationException("The platform bot has no username.");
            }

            return _username;
        }
        finally
        {
            _usernameLock.Release();
        }
    }

    internal static string DeriveWebhookSecret(string base64Key, long botId)
    {
        var key = TelegramOptionsValidator.TryDecodeKey(base64Key)
            ?? throw new InvalidOperationException("Telegram:TokenEncryptionKey must be base64 of exactly 32 bytes.");
        var mac = HMACSHA256.HashData(
            key, Encoding.ASCII.GetBytes("platform-webhook:" + botId.ToString(CultureInfo.InvariantCulture)));
        return Base64Url.EncodeToString(mac);
    }
}
