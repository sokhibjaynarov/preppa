using System.Text.Json;
using Oshpazim.Domain.Addresses;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Tests.Addresses;

/// <summary>
/// Step 15 (D1): the bot summary labels entrance, floor and apartment by the Mini App's rule. Both formatters run the
/// cases of <c>tests/fixtures/address-details.json</c> (the Mini App's in <c>web/miniapp/src/ui/address.test.ts</c>), so
/// they cannot drift; the labels here are the standard <c>cook.summary.*</c> templates, so the fixture pins them too.
/// </summary>
public sealed class AddressDetailFormatTests
{
    public static TheoryData<string, string, string?, string?> Cases()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "address-details.json")));
        var cases = new TheoryData<string, string, string?, string?>();
        foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(
                row.GetProperty("field").GetString()!,
                row.GetProperty("lang").GetString()!,
                row.GetProperty("value").GetString(),
                row.GetProperty("expected").GetString());
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void LabelsOnlyDigits(string field, string lang, string? value, string? expected)
    {
        Assert.True(DefaultTemplates.TryGet($"cook.summary.{field}", Enum.Parse<Language>(lang, ignoreCase: true), out var label));

        Assert.Equal(expected, AddressDetailFormat.Format(value, label));
    }
}
