using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;

namespace Preppa.Domain.Cooks;

/// <summary>A row of the menu and how many of it.</summary>
public sealed record WebCartLine(long MenuItemId, int Qty);

/// <summary>
/// What a visitor chose on a cook's public site (21-qadam), on its way to Telegram, where the order is placed. It holds
/// dishes only, nothing about the person, and it takes no portion: it is a list, not an order.
/// </summary>
public sealed class WebCart : ICookOwned
{
    public const int MaxLines = 50;

    public const int MaxQty = 99;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private const int TokenBytes = 16;

    public long Id { get; set; }

    public long CookId { get; set; }

    public long MenuId { get; set; }

    /// <summary>
    /// 128 random bits, 22 characters: with <c>w_</c> it fits Telegram's 64 for a start parameter. Kept as it is, not hashed:
    /// a repeated save answers the same link, and whoever has it reads only a list of dishes.
    /// </summary>
    public required string Token { get; set; }

    /// <summary><see cref="WebCartLine"/>s as jsonb.</summary>
    public required string Lines { get; set; }

    /// <summary>The visitor's cart: a change of it is saved into the same row, and the link stays.</summary>
    public Guid ClientRequestId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When the Mini App first read it.</summary>
    public DateTimeOffset? OpenedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    public static bool AreValid(IReadOnlyCollection<WebCartLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Count is > 0 and <= MaxLines
            && lines.All(line => line is { MenuItemId: > 0, Qty: >= 1 and <= MaxQty })
            && lines.Select(line => line.MenuItemId).Distinct().Count() == lines.Count;
    }

    public static string Write(IEnumerable<WebCartLine> lines) => JsonSerializer.Serialize(lines, JsonSerializerOptions.Web);

    public static List<WebCartLine> Read(string lines) => JsonSerializer.Deserialize<List<WebCartLine>>(lines, JsonSerializerOptions.Web) ?? [];
}
