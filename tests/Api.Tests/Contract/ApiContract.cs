using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Preppa.Api.Tests.Contract;

/// <summary>
/// The contract between the API and its two web apps: what every endpoint they call takes and answers, as OpenAPI 3.1. All of
/// it is sorted, so the same API always gives the same text, <c>web/contract/openapi.json</c>.
/// </summary>
/// <remarks>
/// <para>An answer always carries all its properties, so each is required. A request needs only what its record cannot do
/// without (<see cref="IsNeeded"/>).</para>
/// <para>A record used both ways gets a second schema, <c>…Input</c>, when it says something else as a request.</para>
/// <para>Only successful answers: a refusal is a problem with a <c>code</c>, whose texts <c>ErrorCodeTranslationsTests</c> checks.</para>
/// </remarks>
internal sealed class ApiContract
{
    /// <summary>
    /// Endpoints that give no JSON to a web app, each with the reason. The Hangfire dashboard would be one more, but the tests'
    /// host runs no jobs and does not map it.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> LeftOut = new Dictionary<string, string>
    {
        ["ANY /health"] = "for the container's health check",
        ["ANY /health/ready"] = "for the container's health check",
        ["GET /api/admin/cooks.csv"] = "a CSV file",
        ["POST /api/client-errors/csp"] = "browsers send it by themselves",
        ["GET /api/cook/orders/{id}/receipts/{receiptId}/image"] = "a picture",
        ["GET /api/customer/orders/{id}/receipts/{receiptId}/image"] = "a picture",
        ["GET /pay/{reference}/{provider}"] = "a page or a redirect to the payment app",
        ["GET /store-page/{**path}"] = "a page",
        ["HEAD /store-page/{**path}"] = "a page",
        ["POST /tg/{botId}"] = "Telegram calls it",
        ["POST /wlcm/webhook"] = "WLCM calls it",
    };

    private const string Prefix = "#/components/schemas/";

    private static readonly JsonSerializerOptions Layout = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ApiDescription api;
    private readonly JsonObject schemas;

    /// <summary>The records and enums the endpoints name, by their C# name and how they are used.</summary>
    private readonly Dictionary<(string Name, Use Use), JsonObject> used = [];

    /// <summary>The schemas of bodies and answers inside the finished paths: their references get the final names at the end.</summary>
    private readonly List<(JsonNode Schema, Use Use)> bodies = [];

    private ApiContract(ApiDescription api)
    {
        this.api = api;
        schemas = api.Document["components"]!["schemas"]!.AsObject();
    }

    private enum Use
    {
        Answer,
        Request,
    }

    public static JsonObject Of(ApiDescription api) => new ApiContract(api).Write();

    public static string Text(JsonObject contract) => contract.ToJsonString(Layout) + "\n";

    private JsonObject Write()
    {
        var paths = Sorted(api.Document["paths"]!.AsObject()
            .Select(path => (path.Key, Value: Sorted(path.Value!.AsObject()
                .Where(operation => !LeftOut.ContainsKey($"{operation.Key.ToUpperInvariant()} {path.Key}"))
                .Select(operation => (operation.Key, (JsonNode)Operation(operation.Value!.AsObject()))))))
            .Where(path => path.Value.Count > 0)
            .Select(path => (path.Key, (JsonNode)path.Value)));

        var split = SayingSomethingElseAsARequest();
        string NameFor(string name, Use use) => use == Use.Request && split.Contains(name) ? name + "Input" : name;
        void Rename(JsonNode schema, Use use)
        {
            foreach (var reference in References(schema).ToList())
            {
                reference["$ref"] = Prefix + NameFor(Target(reference), use);
            }
        }

        foreach (var (schema, use) in bodies)
        {
            Rename(schema, use);
        }

        var named = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var ((name, use), schema) in used)
        {
            Rename(schema, use);
            var final = NameFor(name, use);
            if (!named.TryAdd(final, schema) && !JsonNode.DeepEquals(named[final], schema))
            {
                throw new InvalidOperationException($"Two records are called {final} in the contract: rename one of them.");
            }
        }

        return new JsonObject
        {
            ["openapi"] = "3.1.1",
            ["info"] = new JsonObject { ["title"] = "Preppa API", ["version"] = "1" },
            ["paths"] = paths,
            ["components"] = new JsonObject { ["schemas"] = Sorted(named.Select(schema => (schema.Key, (JsonNode)schema.Value))) },
        };
    }

    private JsonObject Operation(JsonObject operation)
    {
        var result = new JsonObject();
        var parameters = (operation["parameters"]?.AsArray() ?? []).Select(parameter => Parameter(parameter!.AsObject()))
            .OrderBy(parameter => parameter["in"]!.GetValue<string>(), StringComparer.Ordinal)
            .ThenBy(parameter => parameter["name"]!.GetValue<string>(), StringComparer.Ordinal).ToArray<JsonNode>();
        if (parameters.Length > 0)
        {
            result["parameters"] = new JsonArray(parameters);
        }

        if (operation["requestBody"] is JsonObject body)
        {
            var request = Body(body, Use.Request);
            if (body["required"]?.GetValue<bool>() == true)
            {
                request["required"] = true;
            }

            result["requestBody"] = request;
        }

        result["responses"] = Sorted(operation["responses"]!.AsObject().Where(answer => answer.Key.StartsWith('2')).Select(answer =>
        {
            var written = Body(answer.Value!.AsObject(), Use.Answer);
            written["description"] = answer.Value["description"]!.DeepClone();
            return (answer.Key, (JsonNode)written);
        }));
        return result;
    }

    /// <summary>A query property of a record is described under its C# name; the apps write it like every other name.</summary>
    private JsonObject Parameter(JsonObject parameter)
    {
        var result = new JsonObject
        {
            ["name"] = JsonNamingPolicy.CamelCase.ConvertName(parameter["name"]!.GetValue<string>()),
            ["in"] = parameter["in"]!.DeepClone(),
        };
        if (parameter["required"]?.GetValue<bool>() == true)
        {
            result["required"] = true;
        }

        result["schema"] = Schema(parameter["schema"]!);
        return result;
    }

    private JsonObject Body(JsonObject body, Use use)
    {
        var result = new JsonObject();
        if (body["content"] is not JsonObject content)
        {
            return result;
        }

        result["content"] = Sorted(content.Select(media =>
        {
            var schema = media.Key == "multipart/form-data" ? Form(media.Value!["schema"]!.AsObject()) : Schema(media.Value!["schema"]!);
            bodies.Add((schema, use));
            Collect(schema, use);
            return (media.Key, (JsonNode)new JsonObject { ["schema"] = schema });
        }));
        return result;
    }

    /// <summary>The generator describes a form of several fields as "all of" one object per field.</summary>
    private JsonObject Form(JsonObject form)
    {
        var parts = form["allOf"]?.AsArray().Select(part => part!.AsObject()) ?? [form];
        var fields = parts.SelectMany(part => part["properties"]!.AsObject()).Select(field => (field.Key, (JsonNode)Schema(field.Value!)));
        return new JsonObject { ["type"] = "object", ["properties"] = Sorted(fields) };
    }

    /// <summary>The records and enums a schema names, and those they name in turn.</summary>
    private void Collect(JsonNode schema, Use use)
    {
        foreach (var name in References(schema).Select(Target))
        {
            if (!used.ContainsKey((name, use)))
            {
                used[(name, use)] = Described(name, use);
                Collect(used[(name, use)], use);
            }
        }
    }

    private JsonObject Described(string name, Use use)
    {
        var schema = schemas[name]!.AsObject();
        if (schema["enum"] is JsonArray words)
        {
            // An enum first met on a nullable property has null among its words; whoever names it says that itself.
            return new JsonObject { ["type"] = "string", ["enum"] = Sorted(words.OfType<JsonNode>().Select(word => word.GetValue<string>())) };
        }

        var members = api.Types[name].Properties.ToDictionary(member => member.Name, StringComparer.Ordinal);

        // What the record computes itself (AddressRequest.Fields) is not read from a body.
        var properties = schema["properties"]!.AsObject()
            .Where(property => use == Use.Answer || members[property.Key] is not { Set: null, AssociatedParameter: null }).ToList();
        return new JsonObject
        {
            ["type"] = "object",
            ["required"] = Sorted(properties.Select(property => property.Key)
                .Where(property => use == Use.Answer ? IsAlwaysWritten(members[property]) : IsNeeded(members[property]))),
            ["properties"] = Sorted(properties.Select(property => (property.Key, (JsonNode)Schema(property.Value!)))),
        };
    }

    private static bool IsAlwaysWritten(JsonPropertyInfo member) =>
        member.ShouldSerialize is null && member.Options.DefaultIgnoreCondition == JsonIgnoreCondition.Never;

    /// <summary>
    /// A C# <c>required</c> member, or a constructor parameter that takes no null and has no default. The API would read a
    /// missing number as 0 and a missing choice as the first one: nothing a client should lean on.
    /// </summary>
    private static bool IsNeeded(JsonPropertyInfo member) =>
        member.IsRequired || member.AssociatedParameter is { HasDefaultValue: false, IsNullable: false };

    /// <summary>
    /// A copy with the keywords the apps' generator (<c>web/scripts/contract.mjs</c>) knows. A keyword that is new here stops
    /// the test: it says something about the API that would otherwise be lost.
    /// </summary>
    private JsonObject Schema(JsonNode schema)
    {
        var result = new JsonObject();
        foreach (var (keyword, value) in schema.AsObject())
        {
            switch (keyword)
            {
                case "$ref" when schemas[Target(schema.AsObject())] is JsonObject plain && !plain.ContainsKey("enum") && !plain.ContainsKey("properties"):
                    return Schema(plain); // an uploaded file, or JSON of any shape (an audit row's before and after)
                case "$ref" or "type" or "format":
                    result[keyword] = value!.DeepClone();
                    break;
                case "items" or "additionalProperties":
                    result[keyword] = Schema(value!);
                    break;
                case "oneOf":
                    result[keyword] = new JsonArray([.. value!.AsArray().Select(option => Schema(option!))]);
                    break;
                case "default":
                    break; // what the API does without the property is not the client's matter
                default:
                    throw new NotSupportedException($"The contract does not know the OpenAPI keyword \"{keyword}\" yet: {schema.ToJsonString()}");
            }
        }

        return result;
    }

    /// <summary>The records and enums used both ways whose request differs from their answer, or that name one of those.</summary>
    private HashSet<string> SayingSomethingElseAsARequest()
    {
        var both = used.Keys.Where(key => key.Use == Use.Answer && used.ContainsKey((key.Name, Use.Request))).Select(key => key.Name).ToList();
        var split = both.Where(name => !JsonNode.DeepEquals(used[(name, Use.Answer)], used[(name, Use.Request)])).ToHashSet(StringComparer.Ordinal);
        while (both.FirstOrDefault(name => !split.Contains(name) && References(used[(name, Use.Request)]).Any(reference => split.Contains(Target(reference))))
            is { } next)
        {
            split.Add(next);
        }

        return split;
    }

    private static IEnumerable<JsonObject> References(JsonNode? node) => node switch
    {
        JsonObject reference when reference.ContainsKey("$ref") => [reference],
        JsonObject parent => parent.SelectMany(member => References(member.Value)),
        JsonArray list => list.SelectMany(References),
        _ => [],
    };

    private static string Target(JsonObject reference) => reference["$ref"]!.GetValue<string>()[Prefix.Length..];

    private static JsonObject Sorted(IEnumerable<(string Key, JsonNode Value)> members) =>
        new(members.OrderBy(member => member.Key, StringComparer.Ordinal).Select(member => KeyValuePair.Create(member.Key, (JsonNode?)member.Value)));

    private static JsonArray Sorted(IEnumerable<string> words) => new([.. words.Order(StringComparer.Ordinal).Select(word => (JsonNode)word)]);
}
