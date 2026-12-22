using System.Text.Json.Nodes;

namespace Preppa.Api.Tests.Contract;

/// <summary>What differs between two contracts, in short lines a failing test can show: <c>DishResponse.photoUrl is gone</c>.</summary>
internal static class ContractDifferences
{
    public static IReadOnlyList<string> Between(JsonObject written, JsonObject current)
    {
        var (before, after) = (Lines(written), Lines(current));
        return
        [
            .. after.Keys.Union(before.Keys).Order(StringComparer.Ordinal).Select(name => (before.GetValueOrDefault(name), after.GetValueOrDefault(name)) switch
            {
                (null, { } now) => now.Length == 0 ? $"{name} is new" : $"{name} is new: {now}",
                ({ } was, null) => was.Length == 0 ? $"{name} is gone" : $"{name} is gone (it was: {was})",
                var (was, now) => was == now ? null : $"{name}: it was {was}, now it is {now}",
            }).OfType<string>(),
        ];
    }

    /// <summary>One line for each thing a client sees: a property, a word of an enum, a query parameter, a body, an answer.</summary>
    private static Dictionary<string, string> Lines(JsonObject contract)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, operations) in contract["paths"]?.AsObject() ?? [])
        {
            foreach (var (method, operation) in operations!.AsObject())
            {
                var name = $"{method.ToUpperInvariant()} {path}";
                foreach (var parameter in operation!["parameters"]?.AsArray() ?? [])
                {
                    var place = parameter!["in"]!.GetValue<string>() == "query" ? "?" : "the path's ";
                    lines[$"{name} {place}{parameter["name"]}"] = Optional(Text(parameter["schema"]), parameter["required"]?.GetValue<bool>() == true);
                }

                if (operation["requestBody"] is { } body)
                {
                    lines[$"{name} takes"] = Optional(Content(body), body["required"]?.GetValue<bool>() == true);
                }

                foreach (var (status, answer) in operation["responses"]!.AsObject())
                {
                    lines[$"{name} answers {status}"] = Content(answer!);
                }
            }
        }

        foreach (var (name, schema) in contract["components"]?["schemas"]?.AsObject() ?? [])
        {
            foreach (var word in schema!["enum"]?.AsArray() ?? [])
            {
                lines[$"{name} \"{word}\""] = string.Empty;
            }

            var required = schema["required"]?.AsArray().Select(property => property!.GetValue<string>()).ToHashSet() ?? [];
            foreach (var (property, value) in schema["properties"]?.AsObject() ?? [])
            {
                lines[$"{name}.{property}"] = Optional(Text(value), required.Contains(property));
            }
        }

        return lines;
    }

    private static string Optional(string text, bool required) => required ? text : text + ", may be left out";

    private static string Content(JsonNode body) =>
        body["content"] is JsonObject content ? string.Join(" or ", content.Select(media => Text(media.Value!["schema"]))) : "nothing";

    private static string Text(JsonNode? schema)
    {
        if (schema?["$ref"] is { } reference)
        {
            return reference.GetValue<string>().Split('/')[^1];
        }

        if (schema?["oneOf"] is JsonArray options)
        {
            return string.Join(" or ", options.Select(Text));
        }

        var types = schema?["type"] switch
        {
            JsonArray several => several.Select(type => type!.GetValue<string>()),
            JsonNode one => [one.GetValue<string>()],
            _ => ["anything"],
        };
        return string.Join(" or ", types.Select(type => type switch
        {
            "array" => $"list of {Text(schema!["items"])}",
            "object" when schema!["additionalProperties"] is { } values => $"{Text(values)} by key",
            "object" => "{ " + string.Join(", ", schema!["properties"]!.AsObject().Select(property => $"{property.Key}: {Text(property.Value)}")) + " }",
            "null" => type,
            _ => schema!["format"] is { } format ? $"{type} ({format})" : type,
        }));
    }
}
