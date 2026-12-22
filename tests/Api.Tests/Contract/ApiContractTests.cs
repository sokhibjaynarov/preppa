using System.Text.Json;
using System.Text.Json.Nodes;

namespace Preppa.Api.Tests.Contract;

/// <summary>
/// The Mini App and the admin panel write the types of the API by hand. <c>web/contract/openapi.json</c> stands between them and
/// the C# records: this class compares it with the API, and each app's <c>src/api/contract.ts</c> compares it with the types. So
/// a record that changes fails here first, and after the file is written again in the app that has to follow.
/// </summary>
public sealed class ApiContractTests(ApiContractTests.Api api) : IClassFixture<ApiContractTests.Api>
{
    private const string WriteSwitch = "PREPPA_WRITE_CONTRACT";

    private const string Command = "dotnet test --project tests/Api.Tests --filter \"FullyQualifiedName~ApiContractTests\"";

    private const int ShownDifferences = 12;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WebContract_SaysWhatTheApiTakesAndAnswers()
    {
        var contract = ApiContract.Of(api.Description);
        var text = ApiContract.Text(contract);
        var file = Path.Combine(RepositoryRoot(), "web", "contract", "openapi.json");

        // Never on CI: there the check would pass on a file nobody has seen.
        if (Environment.GetEnvironmentVariable(WriteSwitch) == "1" && Environment.GetEnvironmentVariable("CI") is null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, text, Ct);
            return;
        }

        var written = File.Exists(file) ? await File.ReadAllTextAsync(file, Ct) : string.Empty;
        Assert.True(written == text, $"""
            The API is not what web/contract/openapi.json tells the web apps:

            {Differences(written, contract)}

            If the API is right:
            1. Write the file again, in the repository's folder:
                 bash:       {WriteSwitch}=1 {Command}
                 PowerShell: $env:{WriteSwitch}=1; {Command}; Remove-Item Env:{WriteSwitch}
            2. In web/miniapp and in web/admin: npm run contract, then npm run build. It names each hand-written type that
               does not fit any more; change the type and the code that uses it.
            3. A body written at the call itself, api.post(path, ...), is compared only where it says "satisfies Api.<Record>":
               look for its path in the apps.
            """);
    }

    /// <summary>Without this a handler that returns a plain <c>IResult</c> would leave its answer out of every comparison.</summary>
    [Fact]
    public void EveryEndpoint_SaysWhatItAnswers_OrIsLeftOutForAReason()
    {
        var routes = api.Description.Routes;
        var silent = routes.Where(route => !ApiContract.LeftOut.ContainsKey(route) && !IsDescribed(route)).Order(StringComparer.Ordinal).ToList();

        Assert.True(silent.Count == 0, $"""
            The contract with the web apps cannot see what these endpoints answer: {string.Join(", ", silent)}.
            Return typed results (Results<Ok<T>, NotFound>, TypedResults.Ok(…)) or add .Produces<T>(). An endpoint whose answer is
            no JSON goes into ApiContract.LeftOut, with the reason.
            """);
        Assert.Empty(ApiContract.LeftOut.Keys.Except(routes));
    }

    /// <summary>The rules behind <c>required</c>: they decide what an app may count on, and what it must send.</summary>
    [Fact]
    public void Contract_KnowsWhatAnAnswerCarriesAndWhatARequestNeeds()
    {
        var schemas = ApiContract.Of(api.Description)["components"]!["schemas"]!;
        string[] Required(string record) => [.. schemas[record]!["required"]!.AsArray().Select(name => name!.GetValue<string>())];
        string[] Properties(string record) => [.. schemas[record]!["properties"]!.AsObject().Select(property => property.Key)];

        Assert.Equal(Properties("MenuResponse"), Required("MenuResponse"));
        Assert.Contains("bonuses", Required("MenuItemResponse")); // null or not, it is written

        Assert.Equal(["category", "price"], Required("DishRequest"));
        Assert.Equal(["listed"], Properties("MenuItemRequest").Intersect(["listed"]).Except(Required("MenuItemRequest"))); // it has a default
        Assert.DoesNotContain("fields", Properties("AddressRequest")); // computed from the others

        // One record, two uses: the cook's pickup place always comes whole, a form may leave parts of it out.
        Assert.Equal(Properties("DeliveryPickup"), Required("DeliveryPickup"));
        Assert.Equal(["enabled"], Required("DeliveryPickupInput"));
        Assert.Equal("#/components/schemas/DeliveryPickupInput", schemas["DeliveryTermsRequest"]!["properties"]!["pickup"]!["oneOf"]![1]!["$ref"]!.GetValue<string>());
        Assert.Null(schemas["DeliveryPointInput"]); // the same both ways
    }

    [Fact]
    public void Differences_NameTheRecordAndThePropertyOrTheEndpoint()
    {
        var before = Contract("""
            {
              "DishResponse": { "required": ["name", "photoUrl", "price"], "properties": {
                "name": { "type": "string" }, "photoUrl": { "type": ["null", "string"] }, "price": { "type": "integer", "format": "int64" } } },
              "DishRequest": { "required": ["name"], "properties": { "name": { "type": "string" } } },
              "MenuStatus": { "type": "string", "enum": ["draft", "open"] }
            }
            """, """
            {
              "get": {
                "parameters": [{ "name": "day", "in": "query", "schema": { "type": "string", "format": "date" } }],
                "responses": { "200": { "content": { "application/json": {
                  "schema": { "type": "array", "items": { "$ref": "#/components/schemas/DishResponse" } } } } } } }
            }
            """);
        var after = Contract("""
            {
              "DishResponse": { "required": ["imageUrl", "name", "price"], "properties": {
                "name": { "type": ["null", "string"] }, "imageUrl": { "type": ["null", "string"] }, "price": { "type": "integer", "format": "int64" } } },
              "DishRequest": { "required": [], "properties": { "name": { "type": "string" } } },
              "MenuStatus": { "type": "string", "enum": ["closed", "draft", "open"] }
            }
            """, """
            {
              "get": { "responses": { "200": { "content": { "application/json": {
                "schema": { "type": "array", "items": { "$ref": "#/components/schemas/MenuStatus" } } } } } } },
              "post": {
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/DishRequest" } } } },
                "responses": { "204": {} } }
            }
            """);

        Assert.Equal(
            [
                "DishRequest.name: it was string, now it is string, may be left out",
                "DishResponse.imageUrl is new: null or string",
                "DishResponse.name: it was string, now it is null or string",
                "DishResponse.photoUrl is gone (it was: null or string)",
                "MenuStatus \"closed\" is new",
                "The answer 200 of GET /api/dishes: it was list of DishResponse, now it is list of MenuStatus",
                "The answer 204 of POST /api/dishes is new: nothing",
                "The body of POST /api/dishes is new: DishRequest",
                "The query value \"day\" of GET /api/dishes is gone (it was: string (date), may be left out)",
            ],
            ContractDifferences.Between(before, after));

        static JsonObject Contract(string schemas, string dishes) => new()
        {
            ["paths"] = new JsonObject { ["/api/dishes"] = JsonNode.Parse(dishes) },
            ["components"] = new JsonObject { ["schemas"] = JsonNode.Parse(schemas) },
        };
    }

    private static string Differences(string written, JsonObject contract)
    {
        if (written.Length == 0)
        {
            return "  The file is missing.";
        }

        try
        {
            var lines = ContractDifferences.Between(JsonNode.Parse(written)!.AsObject(), contract);
            return lines.Count == 0
                ? "  Only its layout differs: it was not written by this test."
                : string.Join('\n', lines.Take(ShownDifferences).Select(line => "  " + line))
                    + (lines.Count > ShownDifferences ? $"\n  … and {lines.Count - ShownDifferences} more" : string.Empty);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return "  The file is not a contract any more (a merge left its marks in it?).";
        }
    }

    /// <summary>A success with a body says which; one without a body (202, 204) is known by its status.</summary>
    private bool IsDescribed(string route)
    {
        var (method, path) = (route[..route.IndexOf(' ')].ToLowerInvariant(), route[(route.IndexOf(' ') + 1)..]);
        var answers = api.Description.Document["paths"]![path]?[method]?["responses"]?.AsObject().Where(answer => answer.Key.StartsWith('2')).ToList() ?? [];
        return answers.Count > 0 && answers.All(answer =>
            answer.Key is "202" or "204" || answer.Value!["content"]?["application/json"]?["schema"] is JsonObject { Count: > 0 });
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Preppa.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Preppa.slnx was not found above the test binaries.");
    }

    /// <summary>The description takes a host to read, so the tests share one.</summary>
    public sealed class Api : IAsyncLifetime
    {
        internal ApiDescription Description { get; private set; } = null!;

        public async ValueTask InitializeAsync() => Description = await ApiDescription.ReadAsync(CancellationToken.None);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
