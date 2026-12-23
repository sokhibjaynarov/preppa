using System.Diagnostics;
using Preppa.Api.ClientErrors;

namespace Preppa.Api.Tests.ClientErrors;

/// <summary>
/// What is left of an error text before it reaches the log, Sentry and the owners: the code that failed, and nothing about
/// a person or a session. The apps clean their reports too, but anyone can post one.
/// </summary>
public sealed class ClientErrorScrubberTests
{
    private const string CourierToken = "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9";
    private const string Jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiI3MDAwMDAwMDAxIiwicm9sZSI6ImN1c3RvbWVyIn0.dGhpcyBpcyBhIHNpZ25hdHVyZQ";
    private const string BotToken = "8100000001" + ":" + "AAtest-token-of-no-bot-at-all-000001"; // in pieces: no secret scanner stops at it

    private static readonly string InitData =
        "query_id=AAF&user=" + Uri.EscapeDataString("""{"id":7000000001,"first_name":"Malika","username":"malika_k"}""")
        + "&auth_date=1766400000&signature=" + new string('b', 86) + "&hash=" + new string('a', 64);

    private static string Clean(string text) => ClientErrorScrubber.Clean(text, 4000);

    [Theory]
    [InlineData("TypeError: Cannot read properties of undefined (reading 'name')")]
    [InlineData("undefined is not an object (evaluating 'e.data.cook')")]
    [InlineData("Minified React error #418")]
    [InlineData("API 500 images_unavailable")]
    [InlineData("Error: [@tma.js/bridge] Unknown environment")]
    [InlineData("index 12 of 345678")]
    [InlineData("Failed to fetch dynamically imported module: CartScreen-mHptW1nG.js")]
    [InlineData("Qn@index-DvtukE44.js:12:3456")]
    [InlineData("at Qn (CustomerAddressFormScreen-DerxCWCX.js:12:3456)")]
    [InlineData("Taom topilmadi: o'zgartirib bo'lmadi")]
    [InlineData("Не удалось открыть экран")]
    public void WhatADeveloperNeeds_Stays(string text) => Assert.Equal(text, Clean(text));

    /// <summary>The apps' own placeholders are not taken for data a second time.</summary>
    [Theory]
    [InlineData("at /c/:token:1:22 (page)")]
    [InlineData("Unexpected token '<', \"…\" is not valid JSON")]
    [InlineData("Bearer :token refused, phone # is taken, bad :data")]
    [InlineData("[token] [url] [initData]")]
    public void AnAlreadyCleanText_StaysAsItIs(string text) => Assert.Equal(text, Clean(text));

    [Theory]
    [InlineData("at Qn (https://app.preppa.uz/assets/CartScreen-mHptW1nG.js:12:3456)", "at Qn (CartScreen-mHptW1nG.js:12:3456)")]
    [InlineData("Qn@https://app.preppa.uz/assets/index-DvtukE44.js:12:3456", "Qn@index-DvtukE44.js:12:3456")]
    [InlineData("@https://app.preppa.uz/assets/index-DvtukE44.js:1:9", "@index-DvtukE44.js:1:9")]
    [InlineData("global code@https://app.preppa.uz/:1:9", "global code@page")]
    [InlineData("at App (http://localhost:5173/src/App.tsx?t=1766400000000:12:34)", "at App (App.tsx:12:34)")]
    [InlineData("see https://react.dev/errors/418?args[]=HTML&args[]= for more", "see page for more")]
    [InlineData("no https://app.preppa.uz/assets/index-DvtukE44.js, see https://react.dev/errors/418.", "no index-DvtukE44.js, see page.")]
    [InlineData("at https://app.preppa.uz/?b=8100000001&m=5#tgWebAppData=query_id%3DAAF&tgWebAppVersion=8.0", "at page")]
    [InlineData("open evil.example/login now", "open page now")]
    [InlineData("GET /api/customer/addresses?group=12_0123456789abcdef failed", "GET /api/customer/addresses failed")]
    public void AnAddress_IsCutToTheFileThatFailed(string text, string expected) => Assert.Equal(expected, Clean(text));

    [Theory]
    [InlineData("Cannot open /c/" + CourierToken, "Cannot open /c/:token")]
    [InlineData("at https://app.preppa.uz/c/" + CourierToken + ":1:22", "at /c/:token:1:22")]
    [InlineData("at https://app.preppa.uz/c/" + CourierToken + "/?x=1#y", "at /c/:token")]
    [InlineData("Cannot open /app/c/" + CourierToken + "?a=b", "Cannot open /app/c/:token")]
    [InlineData("token " + CourierToken, "token :token")]
    [InlineData("at https://app.preppa.uz/?c=" + CourierToken, "at page")]
    [InlineData("/c/abcdefgh", "/c/:token")]
    public void ACourierLink_LosesItsToken(string text, string expected) => Assert.Equal(expected, Clean(text));

    [Theory]
    [InlineData("Authorization: Bearer " + Jwt + " refused", "Authorization: Bearer :token refused")]
    [InlineData("bot " + BotToken + " is wrong", "bot :token is wrong")]
    [InlineData("https://api.telegram.org/bot" + BotToken + "/getMe", "page")]
    [InlineData("code=" + CourierToken, "code=…")]
    [InlineData("hash 0f1e2d3c4b5a69788796a5b4c3d2e1f0", "hash :token")]
    public void ATokenOrAKey_IsRemoved(string text, string expected) => Assert.Equal(expected, Clean(text));

    [Fact]
    public void InitData_IsRemoved_Whole_InPieces_AndEncoded()
    {
        string[] texts =
        [
            $"bad {InitData}",
            $"Invalid value for launch params: tgWebAppData={Uri.EscapeDataString(InitData)}&tgWebAppVersion=8.0",
            "bad " + InitData[30..],
            "bad tgWebAppData=AAF",
            """bad {"id":7000000001,"first_name":"Malika","username":"malika_k"}""",
        ];

        Assert.All(texts, text => Assert.DoesNotMatch("Malika|malika_k|7000000001|aaaa|bbbb|AAF|first_name", Clean(text)));
        Assert.All(texts, text => Assert.Matches("^(bad|Invalid value for launch params:) ", Clean(text)));
    }

    /// <summary>V8 and WebKit quote the text they could not parse: a piece of an answer of the API.</summary>
    [Theory]
    [InlineData("Unexpected token 'A', \"Aziz Karimov\" is not valid JSON")]
    [InlineData("Unexpected token 'x', ...\"\"Aziz\",\"addressText\":\"Amir Temur 12\",x\"... is not valid JSON")]
    [InlineData("JSON Parse error: Unexpected identifier \"Aziz\"")]
    [InlineData("JSON Parse error: \"addressText\":\"Amir Temur")] // cut inside a quote
    public void DataAParserQuotes_IsRemoved(string text)
    {
        Assert.DoesNotMatch("Aziz|Karimov|Temur|address", Clean(text));
        Assert.Contains("JSON", Clean(text), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mail malika.k+1@example.com now", "mail [email] now")]
    [InlineData("phone +998901234567 is taken", "phone # is taken")]
    [InlineData("phone +998 90 123-45-67 is taken", "phone # is taken")]
    [InlineData("phone (90) 123 45 67", "phone (#")]
    [InlineData("card 8600 1234 5678 9012", "card #")]
    [InlineData("user 7000000001", "user #")]
    [InlineData("user ７０００００００01", "user #")]
    [InlineData("hello @malika_k", "hello @…")]
    public void APersonsData_IsRemoved(string text, string expected) => Assert.Equal(expected, Clean(text));

    /// <summary>One report is one line: nothing in it can look like another line of the log or change how it is shown.</summary>
    [Fact]
    public void ControlCharacters_NeverReachTheLog()
    {
        var clean = Clean("first\r\nfail: Preppa.Api[0]\n\tforged\u2028line\u0085two \u001b[31mred\u001b[0m \u202Eabc\u0000\u200B\uFEFF end\uD83D");

        Assert.Equal("first | fail: Preppa.Api[0] | forged | line | two [31mred[0m abc end", clean);
    }

    [Fact]
    public void Lengths_AreCut_NeverInsideATokenOrACharacter()
    {
        Assert.Equal(300, ClientErrorScrubber.Clean(string.Concat(Enumerable.Repeat("ab ", 5_000)), 300).Length);
        Assert.DoesNotContain("AbCdEf", ClientErrorScrubber.Clean(string.Concat(Enumerable.Repeat("ab ", 193)) + "xx " + CourierToken, 300), StringComparison.Ordinal);
        Assert.Equal(new string('a', 9), ClientErrorScrubber.Clean(new string('a', 9) + "😀", 10));
        Assert.Equal("", ClientErrorScrubber.Clean("  \r\n ", 10));
    }

    /// <summary>Anyone can post a text made to be slow.</summary>
    [Fact]
    public void ATextMadeToBeSlow_IsNot()
    {
        string[] pieces = ["a", "1", "1 ", "=", "x=", "%4", "a.", "/c/", "\"", "@", "a@", "eyJ", "://", "a-", "((", "1:", "?", "\\", "+1-"];
        var started = Stopwatch.GetTimestamp();

        foreach (var piece in pieces)
        {
            Clean(string.Concat(Enumerable.Repeat(piece, 16_000 / piece.Length)));
        }

        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(3), $"{Stopwatch.GetElapsedTime(started)}");
    }
}
