using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Auth;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// The group a customer came from, carried by the group post's button (<c>startapp=m_&lt;menuId&gt;_g_&lt;ref&gt;</c>)
/// into the Mini App, where it decides which addresses onboarding offers: only the addresses linked to that group
/// (<c>group_addresses</c>), so a customer never sees the cook's other client companies.
/// A ref is <c>&lt;groupId&gt;_&lt;signature&gt;</c>: the id alone is a sequential number anyone could change to list
/// another group's addresses, so the server signs it (HMAC-SHA256, truncated to 64 bits, 16 hex characters) with a key
/// derived from the JWT signing key. Knowing a valid ref means having seen that group's post.
/// </summary>
public sealed class GroupRefs(IOptions<AuthOptions> options)
{
    private const int SignatureHexLength = 16;

    private static readonly byte[] KeyInfo = Encoding.ASCII.GetBytes("oshpazim/group-ref/v1");

    private readonly Lazy<byte[]> _key = new(() =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, options.Value.CreateSigningKey().Key, 32, salt: [], info: KeyInfo));

    /// <summary>The signed ref of a group (<c>tg_groups.id</c>); at most 36 characters, <c>[0-9a-f_]</c>.</summary>
    public string Create(long groupId) =>
        groupId.ToString(CultureInfo.InvariantCulture) + "_" + Sign(groupId);

    /// <summary>The group id of a well-formed ref with a valid signature; otherwise false.</summary>
    public bool TryRead(string? value, out long groupId)
    {
        groupId = 0;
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

        groupId = id;
        return true;
    }

    private string Sign(long groupId)
    {
        var mac = HMACSHA256.HashData(_key.Value, Encoding.ASCII.GetBytes(groupId.ToString(CultureInfo.InvariantCulture)));
        return Convert.ToHexStringLower(mac.AsSpan(0, SignatureHexLength / 2));
    }
}
