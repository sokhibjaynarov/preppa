using Microsoft.Extensions.Options;
using Preppa.Api.Auth;
using Preppa.Api.Billing.Online;
using Preppa.Api.Telegram;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: a pay link carries <c>&lt;invoiceId&gt;_&lt;16 hex&gt;</c>, signed with a key of its own derived from the JWT
/// key, so a sequential invoice id cannot be changed into another cook's invoice.
/// </summary>
public sealed class InvoicePayRefsTests
{
    private static IOptions<AuthOptions> Auth(string key = TestSettings.JwtSigningKey) =>
        Options.Create(new AuthOptions { JwtSigningKey = key });

    private static InvoicePayRefs Refs(string key = TestSettings.JwtSigningKey) => new(Auth(key));

    [Fact]
    public void Create_ThenTryRead_RoundTrips()
    {
        var value = Refs().Create(42);

        Assert.Matches("^42_[0-9a-f]{16}$", value);
        Assert.True(Refs().TryRead(value, out var invoiceId));
        Assert.Equal(42, invoiceId);
    }

    [Fact]
    public void Signature_IsNotTheGroupRefOne()
    {
        // Same id, same JWT key: a group ref must never open an invoice (and back).
        var group = new GroupRefs(Auth()).Create(42);

        Assert.NotEqual(group, Refs().Create(42));
        Assert.False(Refs().TryRead(group, out _));
    }

    [Theory]
    [InlineData("other-id")]
    [InlineData("no-signature")]
    [InlineData("zero-id")]
    [InlineData("letters-id")]
    [InlineData("too-long")]
    [InlineData("upper-hex")]
    [InlineData("other-key")]
    [InlineData("empty")]
    [InlineData("null")]
    public void TryRead_RejectsTampered(string kind)
    {
        var refs = Refs();
        var signature = refs.Create(43)[3..];
        var value = kind switch
        {
            "other-id" => "42_" + signature,
            "no-signature" => "42_",
            "zero-id" => "0_" + refs.Create(43)[3..],
            "letters-id" => "abc_" + signature,
            "too-long" => new string('1', 24) + "_" + signature,
            "upper-hex" => "43_" + signature.ToUpperInvariant(),
            "other-key" => Refs("b3RoZXItand0LXNpZ25pbmcta2V5LWZvci10ZXN0cy0=").Create(43),
            "empty" => "",
            _ => null,
        };

        Assert.False(refs.TryRead(value, out var invoiceId));
        Assert.Equal(0, invoiceId);
    }
}
