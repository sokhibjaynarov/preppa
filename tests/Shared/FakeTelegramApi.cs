using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Preppa.Tests.Shared;

/// <summary>One Bot API request the fake received. <see cref="Fields"/> holds each parameter as JSON text.</summary>
public sealed record TelegramCall(
    string Token, long BotId, string Method, IReadOnlyDictionary<string, string> Fields, IReadOnlyList<string> Files, IReadOnlyList<byte[]> FileContents)
{
    /// <summary>A string parameter (unquoted), a number or bool as text, or an object/array as JSON.</summary>
    public string? Field(string name) => Fields.TryGetValue(name, out var json) ? Unquote(json) : null;

    public JsonNode? Json(string name) => Fields.TryGetValue(name, out var json) ? JsonNode.Parse(json) : null;

    private static string Unquote(string json) =>
        json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json)! : json;
}

/// <summary>A scripted answer: <c>{"ok":true,"result":…}</c> or <c>{"ok":false,…}</c>.</summary>
public sealed record FakeTelegramResponse(JsonNode? Result, int? ErrorCode = null, string? Description = null, int? RetryAfter = null)
{
    public static FakeTelegramResponse Ok(JsonNode? result) => new(result);

    public static FakeTelegramResponse Error(int code, string description, int? retryAfter = null) =>
        new(null, code, description, retryAfter);

    public static FakeTelegramResponse TooManyRequests(int retryAfter) =>
        Error(429, $"Too Many Requests: retry after {retryAfter}", retryAfter);

    /// <summary>The answer's first bytes come and then the connection breaks, or, <paramref name="stalled"/>, nothing more comes.</summary>
    public FakeTelegramResponse CutOff(bool stalled = false) => this with { Rest = new LostRest(stalled) };

    /// <summary>What is left of a body that never comes whole; null for a whole answer.</summary>
    internal Stream? Rest { get; private init; }

    private sealed class LostRest(bool stalled) : MemoryStream("{\"ok\":true,"u8.ToArray(), writable: false)
    {
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            await ReadAsync(buffer.AsMemory(offset, count), cancellationToken);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length)
            {
                return await base.ReadAsync(buffer, cancellationToken);
            }

            if (stalled)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            throw new IOException("The response ended prematurely.");
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            var buffer = new byte[bufferSize];
            while (true)
            {
                var read = await ReadAsync(buffer.AsMemory(), cancellationToken);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
    }
}

/// <summary>
/// An in-memory Bot API behind <c>HttpClient</c>: records every call and answers it with a script, a handler or
/// a sensible default. Tokens appear only in <see cref="TelegramCall.Token"/>; nothing is logged.
/// </summary>
public sealed class FakeTelegramApi : HttpMessageHandler
{
    private readonly ConcurrentQueue<TelegramCall> _calls = new();
    private readonly List<(long BotId, string Method, Func<TelegramCall, bool>? Match, FakeTelegramResponse Response)> _scripted = [];
    private readonly ConcurrentDictionary<(long BotId, string Method), Func<TelegramCall, FakeTelegramResponse>> _handlers = new();
    private readonly ConcurrentDictionary<long, string> _managedTokens = new();
    private readonly List<(long BotId, string Method, Func<TelegramCall, bool> Match, TaskCompletionSource<FakeTelegramResponse?> Release)> _holds = [];
    private readonly ConcurrentDictionary<long, bool> _profilePhotos = new();
    private readonly ConcurrentDictionary<string, bool> _revokedTokens = new(StringComparer.Ordinal);
    private long _nextMessageId = 100;

    /// <summary>
    /// Bytes served for any file download (<c>/file/bot&lt;token&gt;/…</c>): a real 1200×900 JPEG, like a photo a cook
    /// sends at registration.
    /// </summary>
    public byte[] FileContent { get; set; } = RegistrationPhoto();

    /// <summary>Username <c>getMe</c> reports for a bot; default <c>bot&lt;id&gt;_bot</c>.</summary>
    public Func<long, string> UsernameOf { get; set; } = botId => "bot" + botId.ToString(CultureInfo.InvariantCulture) + "_bot";

    /// <summary><c>has_main_web_app</c> that <c>getMe</c> reports.</summary>
    public bool HasMainWebApp { get; set; }

    /// <summary>What <c>getChatMemberCount</c> reports.</summary>
    public int MemberCount { get; set; } = 12;

    /// <summary><c>can_manage_bots</c> that <c>getMe</c> reports.</summary>
    public bool CanManageBots { get; set; } = true;

    public IReadOnlyList<TelegramCall> Calls => [.. _calls];

    public IReadOnlyList<TelegramCall> CallsTo(string method) => [.. _calls.Where(call => call.Method == method)];

    public IReadOnlyList<TelegramCall> CallsTo(long botId, string method) =>
        [.. _calls.Where(call => call.BotId == botId && call.Method == method)];

    /// <summary>The next calls of <paramref name="method"/> by <paramref name="botId"/> get these answers, in order.</summary>
    public void Enqueue(long botId, string method, params FakeTelegramResponse[] responses) =>
        Enqueue(botId, method, match: null, responses);

    /// <summary>
    /// As <see cref="Enqueue(long, string, FakeTelegramResponse[])"/>, only for calls <paramref name="match"/> accepts:
    /// for a bot that parallel tests share (the platform bot), so another test's call does not take the answer.
    /// </summary>
    public void Enqueue(long botId, string method, Func<TelegramCall, bool>? match, params FakeTelegramResponse[] responses)
    {
        lock (_scripted)
        {
            foreach (var response in responses)
            {
                _scripted.Add((botId, method, match, response));
            }
        }
    }

    /// <summary>
    /// The next matching call waits until the returned source is completed: with a response to answer with, or with
    /// null for the usual answer. Lets a test look at the server while it is inside a handler.
    /// </summary>
    public TaskCompletionSource<FakeTelegramResponse?> Hold(long botId, string method, Func<TelegramCall, bool> match)
    {
        var release = new TaskCompletionSource<FakeTelegramResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_holds)
        {
            _holds.Add((botId, method, match, release));
        }

        return release;
    }

    /// <summary>Every call of <paramref name="method"/> by <paramref name="botId"/> without a scripted answer goes to the handler.</summary>
    public void On(long botId, string method, Func<TelegramCall, FakeTelegramResponse> handler) => _handlers[(botId, method)] = handler;

    /// <summary>
    /// From now on every call with this token is refused with 401, as Telegram does once a token was revoked or its bot
    /// deleted (a script for one method alone would leave <c>getMe</c> working, which never happens).
    /// </summary>
    public void Revoke(string token) => _revokedTokens[token] = true;

    /// <summary>The token <c>getManagedBotToken</c> returns for a managed bot.</summary>
    public void SetManagedBotToken(long botId, string token) => _managedTokens[botId] = token;

    /// <summary>Whether <c>getUserProfilePhotos</c> reports a photo for the user.</summary>
    public void SetProfilePhoto(long userId, bool hasPhoto) => _profilePhotos[userId] = hasPhoto;

    public void Clear() => _calls.Clear();

    /// <summary>Waits until a call matching <paramref name="predicate"/> arrives.</summary>
    public async Task<TelegramCall> WaitForAsync(Func<TelegramCall, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (DateTime.UtcNow < deadline)
        {
            if (_calls.FirstOrDefault(predicate) is { } call)
            {
                return call;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The expected Bot API call did not arrive.");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // /bot<token>/<method> or /file/bot<token>/<path>
        var segments = request.RequestUri!.AbsolutePath.Trim('/').Split('/', 3);
        if (segments[0] == "file")
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(FileContent) };
        }

        var token = Uri.UnescapeDataString(segments[0]["bot".Length..]);
        var method = segments[1];
        var botId = long.Parse(token.AsSpan(0, token.IndexOf(':', StringComparison.Ordinal)), CultureInfo.InvariantCulture);
        var (fields, files, contents) = await ReadFieldsAsync(request.Content, cancellationToken);
        var call = new TelegramCall(token, botId, method, fields, files, contents);
        _calls.Enqueue(call);

        TaskCompletionSource<FakeTelegramResponse?>? held = null;
        lock (_holds)
        {
            var index = _holds.FindIndex(hold => hold.BotId == botId && hold.Method == method && hold.Match(call));
            if (index >= 0)
            {
                held = _holds[index].Release;
                _holds.RemoveAt(index);
            }
        }

        if (held is not null && await held.Task.WaitAsync(cancellationToken) is { } heldResponse)
        {
            return ToHttp(heldResponse);
        }

        if (_revokedTokens.ContainsKey(token))
        {
            return ToHttp(FakeTelegramResponse.Error(401, "Unauthorized"));
        }

        var response = TakeScripted(call)
            ?? (_handlers.TryGetValue((botId, method), out var handler) ? handler(call) : Default(call));
        return ToHttp(response);
    }

    private FakeTelegramResponse? TakeScripted(TelegramCall call)
    {
        lock (_scripted)
        {
            var index = _scripted.FindIndex(entry =>
                entry.BotId == call.BotId && entry.Method == call.Method && (entry.Match is null || entry.Match(call)));
            if (index < 0)
            {
                return null;
            }

            var response = _scripted[index].Response;
            _scripted.RemoveAt(index);
            return response;
        }
    }

    public static byte[] RegistrationPhoto()
    {
        using var bitmap = new SkiaSharp.SKBitmap(1200, 900);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            canvas.Clear(SkiaSharp.SKColors.Teal);
        }

        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    private FakeTelegramResponse Default(TelegramCall call) => call.Method switch
    {
        "getMe" => FakeTelegramResponse.Ok(new JsonObject
        {
            ["id"] = call.BotId,
            ["is_bot"] = true,
            ["first_name"] = "Bot",
            ["username"] = UsernameOf(call.BotId),
            ["can_join_groups"] = true,
            ["can_read_all_group_messages"] = false,
            ["supports_inline_queries"] = false,
            ["can_connect_to_business"] = false,
            ["has_main_web_app"] = HasMainWebApp,
            ["can_manage_bots"] = CanManageBots,
        }),
        "getManagedBotToken" or "replaceManagedBotToken" => FakeTelegramResponse.Ok(
            _managedTokens.TryGetValue(long.Parse(call.Field("user_id")!, CultureInfo.InvariantCulture), out var token)
                ? token
                : call.Field("user_id") + ":managed-token"),
        "sendMessage" => FakeTelegramResponse.Ok(new JsonObject
        {
            ["message_id"] = Interlocked.Increment(ref _nextMessageId),
            ["date"] = 1_700_000_000,
            ["chat"] = new JsonObject
            {
                ["id"] = long.Parse(call.Field("chat_id")!, CultureInfo.InvariantCulture),
                ["type"] = call.Field("chat_id")!.StartsWith('-') ? "supergroup" : "private",
            },
            ["text"] = call.Field("text"),
        }),
        "sendPhoto" => FakeTelegramResponse.Ok(new JsonObject
        {
            ["message_id"] = Interlocked.Increment(ref _nextMessageId),
            ["date"] = 1_700_000_000,
            ["chat"] = new JsonObject
            {
                ["id"] = long.Parse(call.Field("chat_id")!, CultureInfo.InvariantCulture),
                ["type"] = call.Field("chat_id")!.StartsWith('-') ? "supergroup" : "private",
            },
            ["photo"] = new JsonArray(new JsonObject { ["file_id"] = "p", ["file_unique_id"] = "p", ["width"] = 800, ["height"] = 600 }),
            ["caption"] = call.Field("caption"),
        }),
        "editMessageText" or "editMessageCaption" => FakeTelegramResponse.Ok(new JsonObject
        {
            ["message_id"] = long.Parse(call.Field("message_id")!, CultureInfo.InvariantCulture),
            ["date"] = 1_700_000_000,
            ["edit_date"] = 1_700_000_100,
            ["chat"] = new JsonObject
            {
                ["id"] = long.Parse(call.Field("chat_id")!, CultureInfo.InvariantCulture),
                ["type"] = call.Field("chat_id")!.StartsWith('-') ? "supergroup" : "private",
            },
            ["text"] = call.Field("text"),
            ["caption"] = call.Field("caption"),
        }),
        "getUserProfilePhotos" => FakeTelegramResponse.Ok(
            _profilePhotos.GetValueOrDefault(long.Parse(call.Field("user_id")!, CultureInfo.InvariantCulture))
                ? new JsonObject
                {
                    ["total_count"] = 1,
                    ["photos"] = new JsonArray(new JsonArray(
                        new JsonObject { ["file_id"] = "small", ["file_unique_id"] = "s", ["width"] = 160, ["height"] = 160 },
                        new JsonObject { ["file_id"] = "big", ["file_unique_id"] = "b", ["width"] = 640, ["height"] = 640 })),
                }
                : new JsonObject { ["total_count"] = 0, ["photos"] = new JsonArray() }),
        "getFile" => FakeTelegramResponse.Ok(new JsonObject
        {
            ["file_id"] = call.Field("file_id"),
            ["file_unique_id"] = "f",
            ["file_size"] = FileContent.Length,
            ["file_path"] = "photos/file_1.jpg",
        }),
        "getChatMemberCount" => FakeTelegramResponse.Ok(MemberCount),
        _ => FakeTelegramResponse.Ok(true),
    };

    private static HttpResponseMessage ToHttp(FakeTelegramResponse response)
    {
        var body = new JsonObject { ["ok"] = response.ErrorCode is null };
        if (response.ErrorCode is int code)
        {
            body["error_code"] = code;
            body["description"] = response.Description;
            if (response.RetryAfter is int retryAfter)
            {
                body["parameters"] = new JsonObject { ["retry_after"] = retryAfter };
            }
        }
        else
        {
            body["result"] = response.Result?.DeepClone();
        }

        return new HttpResponseMessage(response.ErrorCode is int status ? (HttpStatusCode)status : HttpStatusCode.OK)
        {
            Content = response.Rest is { } rest ? new StreamContent(rest) : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    private static async Task<(Dictionary<string, string> Fields, List<string> Files, List<byte[]> Contents)> ReadFieldsAsync(
        HttpContent? content, CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var files = new List<string>();
        var contents = new List<byte[]>();
        switch (content)
        {
            case null:
                break;

            case MultipartFormDataContent multipart:
                foreach (var part in multipart)
                {
                    var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? "";
                    if (part.Headers.ContentDisposition?.FileName is not null || part is StreamContent)
                    {
                        files.Add(name);
                        contents.Add(await part.ReadAsByteArrayAsync(cancellationToken));
                        continue;
                    }

                    var text = await part.ReadAsStringAsync(cancellationToken);
                    fields[name] = LooksLikeJson(text) ? text : JsonSerializer.Serialize(text);
                }

                break;

            default:
                var json = await content.ReadAsStringAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(json) && JsonNode.Parse(json) is JsonObject body)
                {
                    foreach (var (name, value) in body)
                    {
                        fields[name] = value?.ToJsonString() ?? "null";
                    }
                }

                break;
        }

        return (fields, files, contents);
    }

    private static bool LooksLikeJson(string text) =>
        text.Length > 0 && (text[0] is '{' or '[' or '"' || text is "true" or "false" || char.IsDigit(text[0]) || text[0] == '-');
}
