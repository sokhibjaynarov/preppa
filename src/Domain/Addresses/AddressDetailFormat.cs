namespace Oshpazim.Domain.Addresses;

/// <summary>
/// An address detail (entrance, floor, apartment) as people read it, the same rule as the Mini App's
/// <c>formatDetail</c> (<c>web/miniapp/src/ui/address.ts</c>): a bare number ("4", what a customer types) gets its label
/// ("4-qavat", "kirish 2"); anything else ("3-qavat", "yerto'la") stays as typed, so a label is never doubled; a blank
/// value is left out. Both run the cases of <c>tests/fixtures/address-details.json</c>.
/// </summary>
public static class AddressDetailFormat
{
    /// <param name="value">The detail as stored; trimmed.</param>
    /// <param name="label">The label template with a <c>{value}</c> placeholder (<c>cook.summary.floor</c>: "{value}-qavat").</param>
    /// <returns>The labelled or unchanged value; null when it is blank.</returns>
    public static string? Format(string? value, string label)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.All(char.IsAsciiDigit) ? label.Replace("{value}", text, StringComparison.Ordinal) : text;
    }
}
