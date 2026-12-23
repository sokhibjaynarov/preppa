using Microsoft.AspNetCore.Http.HttpResults;
using Preppa.Api.Cooks;
using Preppa.Domain;
using Preppa.Domain.Cooks;

namespace Preppa.Api.Addresses;

/// <summary>The address fields every form sends (SPEC "Manzillar va xarita" → "Maydonlar"); each one trimmed line, empty → null.</summary>
public sealed record AddressFields(
    string? Name, double? Lat, double? Lng, string? AddressText, string? Entrance, string? Floor, string? Apartment,
    string? Landmark, string? Note);

/// <summary>Validation and copying of <see cref="AddressFields"/>, the same for the customer and the cook.</summary>
internal static class AddressInput
{
    /// <summary>Lengths (400 with the field names), or null.</summary>
    public static Dictionary<string, string[]>? Validate(AddressFields fields)
    {
        var errors = new Dictionary<string, string[]>();
        if (Clean(fields.Name) is not { Length: > 0 and <= Address.MaxName })
        {
            errors["name"] = [$"1–{Address.MaxName} characters."];
        }

        if (Clean(fields.AddressText) is { Length: > Address.MaxText })
        {
            errors["addressText"] = [$"At most {Address.MaxText} characters."];
        }

        foreach (var (key, value) in new[]
        {
            ("entrance", fields.Entrance), ("floor", fields.Floor), ("apartment", fields.Apartment),
            ("landmark", fields.Landmark), ("note", fields.Note),
        })
        {
            if (Clean(value) is { Length: > Address.MaxField })
            {
                errors[key] = [$"At most {Address.MaxField} characters."];
            }
        }

        return errors.Count > 0 ? errors : null;
    }

    public static void Apply(Address address, AddressFields fields)
    {
        address.Name = Clean(fields.Name)!;
        address.Lat = fields.Lat;
        address.Lng = fields.Lng;
        address.AddressText = Clean(fields.AddressText);
        address.Entrance = Clean(fields.Entrance);
        address.Floor = Clean(fields.Floor);
        address.Apartment = Clean(fields.Apartment);
        address.Landmark = Clean(fields.Landmark);
        address.Note = Clean(fields.Note);
    }

    /// <summary>The point and text rule (<see cref="AddressRules.Check"/>) as a coded 400, or null.</summary>
    public static ProblemHttpResult? Problem(Address address, AddressAuthor author) => AddressRules.Check(address, author) switch
    {
        AddressProblem.PointRequired => CookProblems.BadRequest("address_point_required", "Put the address on the map."),
        AddressProblem.PointInvalid => CookProblems.BadRequest("address_point_invalid", "The map point is not valid."),
        AddressProblem.TextRequired => CookProblems.BadRequest("address_text_required", "Write the address."),
        _ => null,
    };

    public static ProblemHttpResult NotFound() =>
        CookProblems.NotFound("address_not_found", "No such address.");

    /// <summary>The id of a creation that made another place's address: somebody else's, or shared where a personal one was sent.</summary>
    public static ProblemHttpResult RequestIdInUse() =>
        CookProblems.Conflict("request_id_in_use", "This request id belongs to another request.");

    public static string? Clean(string? value) => SingleLine.Of(value);
}
