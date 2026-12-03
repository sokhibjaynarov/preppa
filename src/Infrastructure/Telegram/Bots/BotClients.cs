using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure.Persistence;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using Telegram.Bot;

namespace Oshpazim.Infrastructure.Telegram.Bots;

/// <summary>
/// One <see cref="TelegramBotClient"/> per bot (SPEC "Texnik qoidalar"). Cook bot tokens are read from
/// <c>cook_bots</c> and decrypted once; <see cref="Invalidate"/> drops a client whose token changed.
/// </summary>
public sealed class BotClients
{
    private readonly TelegramHttp _http;
    private readonly IServiceScopeFactory _scopes;
    private readonly ConcurrentDictionary<long, ITelegramBotClient> _cookBots = new();
    private readonly ConcurrentDictionary<long, int> _generations = new();

    public BotClients(TelegramHttp http, IOptions<TelegramOptions> options, IServiceScopeFactory scopes)
    {
        _http = http;
        _scopes = scopes;

        var token = options.Value.PlatformBotToken;
        PlatformBotId = ParseBotId(token);
        Platform = Create(token);
    }

    /// <summary>The platform bot's id: the token's numeric prefix.</summary>
    public long PlatformBotId { get; }

    public ITelegramBotClient Platform { get; }

    public BotTarget PlatformTarget => new(PlatformBotId, CookId: null);

    /// <summary>The bot id in a token (<c>&lt;bot id&gt;:&lt;secret&gt;</c>).</summary>
    public static long ParseBotId(string token)
    {
        var colon = token.IndexOf(':', StringComparison.Ordinal);
        return colon > 0
            && long.TryParse(token.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new ArgumentException("The value is not a bot token.", nameof(token));
    }

    /// <summary>An uncached client, for a token that is not stored yet. Telegram.Bot's own 429 retry is off.</summary>
    public ITelegramBotClient Create(string token) =>
        new TelegramBotClient(new TelegramBotClientOptions(token) { RetryCount = 0 }, _http.Client);

    /// <exception cref="BotNotFoundException">No <c>cook_bots</c> row for the bot.</exception>
    public async ValueTask<ITelegramBotClient> GetAsync(long botId, CancellationToken cancellationToken)
    {
        if (botId == PlatformBotId)
        {
            return Platform;
        }

        if (_cookBots.TryGetValue(botId, out var cached))
        {
            return cached;
        }

        var generation = _generations.GetValueOrDefault(botId);
        string token;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            // Platform code: the bot id alone names the row, across cooks.
            var db = scope.ServiceProvider.GetRequiredService<OshpazimDbContext>();
            var encrypted = await db.CookBots
                .IgnoreQueryFilters([TenantFilter.Name])
                .Where(bot => bot.BotId == botId)
                .Select(bot => bot.TokenEncrypted)
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new BotNotFoundException(botId);
            token = scope.ServiceProvider.GetRequiredService<IBotTokenProtector>().Unprotect(botId, encrypted);
        }

        var client = Create(token);

        // A token replaced while this one was being read must not land in the cache.
        return _generations.GetValueOrDefault(botId) == generation ? _cookBots.GetOrAdd(botId, client) : client;
    }

    /// <summary>Forget the bot's client; the next call reads the token again.</summary>
    public void Invalidate(long botId)
    {
        _generations.AddOrUpdate(botId, 1, (_, generation) => generation + 1);
        _cookBots.TryRemove(botId, out _);
    }
}
