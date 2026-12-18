using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Preppa.Api.Auth;

namespace Preppa.Api.Billing.Online;

/// <summary>
/// The invoice a pay link opens (step 19c, <c>/pay/{ref}/{app}</c>). A ref is <c>&lt;invoiceId&gt;_&lt;signature&gt;</c>:
/// the id alone is a sequential number anyone could change to another cook's invoice, so the server signs it
/// (HMAC-SHA256 truncated to 64 bits, 16 lowercase hex characters) with a key of its own derived from the JWT signing
/// key (the scheme of <see cref="Telegram.GroupRefs"/>, another HKDF purpose). Knowing a valid ref means having
/// received that invoice's message; it only lets someone pay the invoice.
/// </summary>
public sealed class InvoicePayRefs(IOptions<AuthOptions> options)
{
    private const int SignatureHexLength = 16;

    private static readonly byte[] KeyInfo = Encoding.ASCII.GetBytes("preppa/invoice-pay/v1");

    private readonly Lazy<byte[]> _key = new(() =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, options.Value.CreateSigningKey().Key, 32, salt: [], info: KeyInfo));

    /// <summary>The signed ref of an invoice; at most 36 characters, <c>[0-9a-f_]</c>.</summary>
    public string Create(long invoiceId) =>
        invoiceId.ToString(CultureInfo.InvariantCulture) + "_" + Sign(invoiceId);

    /// <summary>
    /// The invoice id of a well-formed ref with a valid signature; otherwise false. Not named <c>TryParse</c>: minimal
    /// API would bind this service as a route value.
    /// </summary>
    public bool TryRead(string? value, out long invoiceId)
    {
        invoiceId = 0;
        if (string.IsNullOrEmpty(value) || value.Length > 40)
        {
            return false;
        }

        var separator = value.IndexOf('_', StringComparison.Ordinal);
        if (separator <= 0 || value.Length - separator - 1 != SignatureHexLength
            || !long.TryParse(value.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || id <= 0)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Sign(id));
        var actual = Encoding.ASCII.GetBytes(value[(separator + 1)..]);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            return false;
        }

        invoiceId = id;
        return true;
    }

    private string Sign(long invoiceId)
    {
        var mac = HMACSHA256.HashData(_key.Value, Encoding.ASCII.GetBytes(invoiceId.ToString(CultureInfo.InvariantCulture)));
        return Convert.ToHexStringLower(mac.AsSpan(0, SignatureHexLength / 2));
    }
}
