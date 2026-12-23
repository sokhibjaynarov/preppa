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
    private static readonly TimeSpan UsernameWait = TimeSpan.FromSeconds(5);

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

    /// <summary>
    /// The platform bot's username (without <c>@</c>), read once with <c>getMe</c>. Who asks for it has somebody waiting (a
    /// button in the panel, a message's text), so a silent Telegram is given up after seconds, not after the client's minute.
    /// </summary>
    /// <exception cref="BotCallFailedException">It is not known yet, and Telegram refused or did not answer.</exception>
    public async ValueTask<string> GetUsernameAsync(CancellationToken cancellationToken)
    {
        if (_username is { } known)
        {
            return known;
        }

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(UsernameWait);
        try
        {
            await _usernameLock.WaitAsync(wait.Token);
            try
            {
                if (_username is null)
                {
                    var me = await _gateway.CallAsync(
                        Target, chatId: null, "getMe", (client, token) => client.GetMe(token), wait.Token);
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
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BotCallFailedException("getMe", null, "no answer in time");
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
