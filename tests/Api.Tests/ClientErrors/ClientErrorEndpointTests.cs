using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Preppa.Api.ClientErrors;
using Preppa.Api.Tests.Deadlines;
using Preppa.Api.Tests.Seed;
using Preppa.Domain.Users;

namespace Preppa.Api.Tests.ClientErrors;

/// <summary>
/// SPEC "Brauzerdagi xatolar": an error in somebody's browser is one cleaned line of the log, and a screen that did not open
/// is also a message to the owners, at most one in 6 hours per app. The endpoints are anonymous: anybody writes these texts.
/// Only this class uses the <c>client-error:*</c> throttle keys.
/// </summary>
public sealed class ClientErrorEndpointTests(ApiPostgresFixture fixture, ClientErrorEndpointTests.LogHost host)
    : IClassFixture<ClientErrorEndpointTests.LogHost>
{
    private const string Errors = "/api/client-errors";
    private const string Csp = "/api/client-errors/csp";
    private const string CourierToken = "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9";

    private readonly int _linesBefore = host.Lines.Count;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What this test wrote into the log of the shared host.</summary>
    private IReadOnlyList<string> Lines => [.. host.Lines.Skip(_linesBefore)];

    /// <summary>The database is unreachable here: a report needs none, and an alert that fails is not the browser's problem.</summary>
    [Theory]
    [InlineData("miniapp", "render", "Error")]
    [InlineData("courier", "chunk", "Error")]
    [InlineData("admin", "error", "Warning")]
    [InlineData("miniapp", "unhandledrejection", "Warning")]
    public async Task AReport_IsOneLineOfTheLog(string app, string kind, string level)
    {
        var status = await host.PostAsync(Errors, JsonSerializer.Serialize(new
        {
            app,
            kind,
            message = "TypeError: x is undefined",
            stack = "TypeError: x is undefined\n    at Qn (https://app.preppa.test/assets/CartScreen-mHptW1nG.js:1:2210)\n    at async Promise.all (index 0)",
            route = "/customer/order",
            newerField = 1,
        }));

        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.StartsWith(
            $"[{level}] Preppa.Api.ClientErrors.ClientErrorReport: Client error in {app} ({kind}) at /customer/order: TypeError: x is undefined"
            + " | TypeError: x is undefined | at Qn (CartScreen-mHptW1nG.js:1:2210) | at async Promise.all (index 0) ",
            Assert.Single(Lines),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StackAndRoute_AreOptional()
    {
        Assert.Equal(HttpStatusCode.NoContent, await host.PostAsync(Errors, """{"app":"admin","kind":"error","message":"x","stack":null,"route":""}"""));

        Assert.Contains("Client error in admin (error) at unknown route: x | no stack ", Assert.Single(Lines), StringComparison.Ordinal);
    }

    /// <summary>The apps clean and cut their reports; this one comes from somebody who does not.</summary>
    [Fact]
    public async Task EveryValue_IsCleanedAndCut_AndStaysOnItsLine()
    {
        var status = await host.PostAsync(Errors, JsonSerializer.Serialize(new
        {
            app = "courier",
            kind = "error",
            message = $"phone +998901234567 {CourierToken}\r\nfail: Preppa.Api[0]\n      forged \u001b[31m" + string.Concat(Enumerable.Repeat(" long", 200)),
            stack = $"at https://app.preppa.test/c/{CourierToken}:1:22\n" + string.Concat(Enumerable.Repeat("deep ", 2_000)),
            route = $"/c/{CourierToken}?tgWebAppData=query_id%3DAAF",
        }));

        Assert.Equal(HttpStatusCode.NoContent, status);
        var line = Assert.Single(Lines);
        Assert.StartsWith(
            "[Warning] Preppa.Api.ClientErrors.ClientErrorReport: Client error in courier (error) at /c/:token: phone # :token | fail: Preppa.Api[0] | forged [31m long long",
            line,
            StringComparison.Ordinal);
        Assert.Contains(" | at /c/:token:1:22 | deep deep", line, StringComparison.Ordinal);
        Assert.DoesNotContain(line, char.IsControl);
        Assert.DoesNotMatch("AbCdEf|9012345|AAF", line);

        // Formatted and structured: every value twice.
        Assert.InRange(line.Length, 2 * 4_000, 2 * (300 + 4_000 + 100) + 500);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("""{"kind":"error","message":"x"}""")]
    [InlineData("""{"app":"landing","kind":"error","message":"x"}""")]
    [InlineData("""{"app":"admin","kind":"fatal","message":"x"}""")]
    [InlineData("""{"app":"admin","kind":"error"}""")]
    [InlineData("""{"app":"admin","kind":"error","message":5}""")]
    [InlineData("""{"app":"admin","kind":"error","message":"x","stack":["at x"]}""")]
    [InlineData("""{"app":"admin","kind":"error","message":"x","route":{}}""")]
    [InlineData("""{"app":"admin","kind":"error","message":"half a character \ud83d"}""")]
    public async Task AMalformedReport_Is400_AndLeavesNoLine(string body)
    {
        Assert.Equal(HttpStatusCode.BadRequest, await host.PostAsync(Errors, body));

        Assert.Empty(Lines);
    }

    /// <summary>16 KB fit; one byte more does not, also when the request does not say how long it is.</summary>
    [Theory]
    [InlineData(Errors, "application/json", """{"app":"admin","kind":"error","message":"x","more":"%"}""")]
    [InlineData(Csp, "application/csp-report", """{"csp-report":{"effective-directive":"img-src","original-policy":"%"}}""")]
    public async Task ABodyOver16Kilobytes_Is413(string path, string contentType, string template)
    {
        var largest = template.Replace("%", new string('a', 16 * 1024 - template.Length + 1), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NoContent, await host.PostAsync(path, largest, contentType));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await host.PostAsync(path, largest + " ", contentType));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await host.PostAsync(path, largest + " ", contentType, chunked: true));

        Assert.Single(Lines);
    }

    /// <summary>A page of another site can send these three without asking (CORS): its visitors would be as many new addresses.</summary>
    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data")]
    [InlineData(null)]
    public async Task OnlyJson_IsRead(string? contentType)
    {
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await host.PostAsync(Errors, """{"app":"admin","kind":"error","message":"x"}""", contentType));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await host.PostAsync(Csp, """{"csp-report":{"effective-directive":"img-src"}}""", contentType));

        Assert.Empty(Lines);
    }

    /// <summary>However many addresses report: 60 lines at once and no more, and one kind never uses up another's.</summary>
    [Fact]
    public async Task TheLogCannotBeFlooded()
    {
        await using var strict = new LogHost(new ClientErrorOptions().Burst);
        const string error = """{"app":"admin","kind":"error","message":"x"}""";
        const string rejection = """{"app":"miniapp","kind":"unhandledrejection","message":"y"}""";
        const string render = """{"app":"admin","kind":"render","message":"z"}""";
        var violations = $"[{string.Join(',', Enumerable.Repeat("""{"type":"csp-violation","body":{"effectiveDirective":"img-src"}}""", 61))}]";

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, await strict.PostAsync(Errors, error));
            Assert.Equal(HttpStatusCode.NoContent, await strict.PostAsync(Errors, rejection));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await strict.PostAsync(Errors, error));
        Assert.Equal(HttpStatusCode.TooManyRequests, await strict.PostAsync(Errors, rejection));
        Assert.Equal(HttpStatusCode.NoContent, await strict.PostAsync(Errors, render));
        Assert.Equal(HttpStatusCode.TooManyRequests, await strict.PostAsync(Csp, violations, "application/reports+json"));

        Assert.Equal(61, strict.Lines.Count(line => line.Contains(": Client error in ", StringComparison.Ordinal)));
        Assert.Equal(60, strict.Lines.Count(line => line.Contains(": CSP: ", StringComparison.Ordinal)));
    }

    /// <summary>Which rule, from where and on which site: never the address of a page (a courier's link) or of what was blocked.</summary>
    [Theory]
    [InlineData( // Chrome, report-uri
        "application/csp-report",
        """
        {"csp-report":{"document-uri":"https://app.preppa.test/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9?b=1#x","referrer":"https://t.me/malika","violated-directive":"img-src",
        "effective-directive":"img-src","original-policy":"default-src 'self'","disposition":"enforce","blocked-uri":"https://tiles.example:8443/planet/14/11200/6100.pbf?user=Malika",
        "source-file":"https://app.preppa.test/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9","script-sample":"malika","status-code":200}}
        """,
        "img-src blocked https://tiles.example:8443 on https://app.preppa.test")]
    [InlineData( // an old browser: the whole rule
        "application/csp-report",
        """{"csp-report":{"document-uri":"https://preppa.test/","violated-directive":"script-src 'self' https://malika.example","blocked-uri":"inline"}}""",
        "script-src blocked inline on https://preppa.test")]
    [InlineData( // the Reporting API: a list, also with other kinds of report
        "application/reports+json",
        """
        [{"type":"deprecation","url":"https://admin.preppa.test/cooks/5","body":{"id":"malika"}},
         {"age":1,"type":"csp-violation","url":"https://admin.preppa.test/cooks/5?q=Malika","user_agent":"x",
          "body":{"documentURL":"https://admin.preppa.test/cooks/5?q=Malika","blockedURL":"data","effectiveDirective":"font-src","sample":"malika","statusCode":200}}]
        """,
        "font-src blocked data on https://admin.preppa.test")]
    [InlineData( // credentials in an address, an extension's page
        "application/csp-report; charset=utf-8",
        """{"csp-report":{"document-uri":"chrome-extension://abcdefgh/malika.html","effective-directive":"connect-src","blocked-uri":"wss://malika:secret@evil.example/x"}}""",
        "connect-src blocked wss://evil.example on chrome-extension")]
    [InlineData( // nothing a browser would send
        "application/csp-report",
        """{"csp-report":{"document-uri":"Malika\nfail: forged","effective-directive":"<b>Malika</b>","blocked-uri":5}}""",
        "other blocked other on other")]
    [InlineData( // a Cyrillic "а" in our own name
        "application/csp-report",
        """{"csp-report":{"document-uri":"https://аdmin.preppa.test/","effective-directive":"img-src","blocked-uri":"https://xn--dmin-7cd.preppa.test/malika"}}""",
        "img-src blocked https://xn--dmin-7cd.preppa.test on other")]
    public async Task ACspReport_IsOneLine_WithOriginsOnly(string contentType, string body, string expected)
    {
        Assert.Equal(HttpStatusCode.NoContent, await host.PostAsync(Csp, body, contentType));

        var line = Assert.Single(Lines);
        Assert.StartsWith($"[Warning] Preppa.Api.ClientErrors.CspViolation: CSP: {expected} ", line, StringComparison.Ordinal);
        Assert.DoesNotMatch("(?i)malika|AbCdEf|11200", line);
    }

    [Theory]
    [InlineData("", 400)]
    [InlineData("{", 400)]
    [InlineData("null", 400)]
    [InlineData("{}", 400)]
    [InlineData("""{"csp-report":"x"}""", 400)]
    [InlineData("""{"csp-report":{"effective-directive":"\ud83d"}}""", 400)]
    [InlineData("""[{"type":"deprecation","body":{"id":"x"}},5,null]""", 204)]
    public async Task WithoutAViolation_NothingIsLogged(string body, int status)
    {
        Assert.Equal((HttpStatusCode)status, await host.PostAsync(Csp, body, "application/csp-report"));

        Assert.Empty(Lines);
    }

    [Fact]
    public async Task AScreenThatDidNotOpen_IsAMessageToTheOwners_OnceInSixHoursPerApp()
    {
        await ClearThrottlesAsync();
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        try
        {
            await ReportAsync("admin", "error", "not an alert");
            await ReportAsync("admin", "unhandledrejection", "not an alert");
            Assert.Empty(await AlertsAsync(owner.TelegramId));

            await ReportAsync("admin", "render", "TypeError: first");
            await ReportAsync("admin", "render", "TypeError: second");
            await ReportAsync("admin", "chunk", "third");
            await ReportAsync("courier", "chunk", "Failed to load CourierScreen-DerxCWCX.js");
            var alerts = await AlertsAsync(owner.TelegramId);
            Assert.Equal(2, alerts.Count);
            Assert.StartsWith("Ilovada xato: admin, render\nTypeError: first\n", alerts[0], StringComparison.Ordinal);
            Assert.StartsWith("Ilovada xato: courier, chunk\nFailed to load CourierScreen-DerxCWCX.", alerts[1], StringComparison.Ordinal);

            await SentEarlierAsync(TimeSpan.FromHours(5.9));
            await ReportAsync("admin", "render", "TypeError: too early");
            Assert.Equal(2, (await AlertsAsync(owner.TelegramId)).Count);

            await SentEarlierAsync(TimeSpan.FromHours(0.1));
            await ReportAsync("admin", "render", "TypeError: later");
            Assert.StartsWith("Ilovada xato: admin, render\nTypeError: later\n", (await AlertsAsync(owner.TelegramId))[2], StringComparison.Ordinal);
        }
        finally
        {
            await DeadlineWorld.WithDbAsync(fixture.Services, db => db.AdminUsers.Where(row => row.UserId == owner.UserId).ExecuteDeleteAsync(CancellationToken.None));
            await ClearThrottlesAsync();
        }
    }

    /// <summary>Anybody can make the bot send this text: it holds no link, no mention and no line of its own.</summary>
    [Fact]
    public async Task TheMessageToTheOwners_HoldsNoLinkOfAStranger()
    {
        await ClearThrottlesAsync();
        var owner = await ApiSeed.SeedAdminAsync(fixture.Services, AdminRole.Owner);
        try
        {
            await ReportAsync("miniapp", "render", "Go to evil.example or https://evil.example/login or evil.example/login, write to @evil_bot\n\nPreppa");

            var alert = Assert.Single(await AlertsAsync(owner.TelegramId));
            Assert.StartsWith("Ilovada xato: miniapp, render\nGo to evil.\u2060example or page or page, write to @… | Preppa\n", alert, StringComparison.Ordinal);
        }
        finally
        {
            await DeadlineWorld.WithDbAsync(fixture.Services, db => db.AdminUsers.Where(row => row.UserId == owner.UserId).ExecuteDeleteAsync(CancellationToken.None));
            await ClearThrottlesAsync();
        }
    }

    private async Task ReportAsync(string app, string kind, string message)
    {
        using var client = fixture.CreateClient();
        using var content = new StringContent(JsonSerializer.Serialize(new { app, kind, message }), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(Errors, content, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private Task<List<string>> AlertsAsync(long telegramId) =>
        DeadlineWorld.WithDbAsync(fixture.Services, async db => (await db.OutboxMessages.AsNoTracking()
                .Where(row => row.ChatId == telegramId && row.Method == "sendMessage").OrderBy(row => row.Id).Select(row => row.Payload).ToListAsync(Ct))
            .Select(payload => JsonNode.Parse(payload!)!["text"]!.GetValue<string>())
            .Where(text => text.StartsWith("Ilovada xato", StringComparison.Ordinal))
            .ToList());

    private Task SentEarlierAsync(TimeSpan by) =>
        DeadlineWorld.WithDbAsync(fixture.Services, db => db.Database.ExecuteSqlAsync(
            $"UPDATE alert_throttles SET sent_at = sent_at - {by} WHERE key LIKE 'client-error:%'", Ct));

    private Task ClearThrottlesAsync() =>
        DeadlineWorld.WithDbAsync(fixture.Services, db => db.Database.ExecuteSqlAsync(
            $"DELETE FROM alert_throttles WHERE key LIKE 'client-error:%'", CancellationToken.None));

    /// <summary>A host with no database that keeps its log.</summary>
    public sealed class LogHost : IAsyncDisposable
    {
        private readonly CapturingLoggerProvider _logs = new();
        private readonly ApiFactory _factory;

        public LogHost()
            : this(burst: 1000)
        {
        }

        internal LogHost(int burst) => _factory = new ApiFactory(
            UnreachablePostgres.ConnectionString(),
            new Dictionary<string, string?> { ["ClientErrors:Burst"] = burst.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            builder => builder.ConfigureLogging(logging => logging.AddProvider(_logs)));

        /// <summary>The lines about browsers, not the host's own (an alert that could not be sent).</summary>
        public IReadOnlyList<string> Lines =>
            [.. _logs.Entries.Where(entry => entry.Contains(": Client error in ", StringComparison.Ordinal) || entry.Contains(": CSP: ", StringComparison.Ordinal))];

        public async Task<HttpStatusCode> PostAsync(string path, string body, string? contentType = "application/json", bool chunked = false)
        {
            using var client = _factory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) };
            if (contentType is not null)
            {
                request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }

            if (chunked)
            {
                request.Headers.TransferEncodingChunked = true;
                request.Content.Headers.ContentLength = null;
            }

            using var response = await client.SendAsync(request, Ct);
            return response.StatusCode;
        }

        public ValueTask DisposeAsync() => _factory.DisposeAsync();
    }
}
