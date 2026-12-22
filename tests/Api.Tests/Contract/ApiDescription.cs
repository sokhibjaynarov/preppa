using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Preppa.Api.ClientErrors;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Preppa.Api.Tests.Contract;

/// <summary>
/// What ASP.NET Core says about the API: its OpenAPI document and the C# type behind each schema. Only the host made here has
/// the generator; the API itself serves no such document and does not reference the package.
/// </summary>
/// <param name="Document">As the generator writes it; <see cref="ApiContract"/> keeps what a web app needs of it.</param>
/// <param name="Types">By the schema's name.</param>
/// <param name="Routes">Every mapped route as <c>GET /api/cook/dishes/{id}</c>, those without a description too.</param>
internal sealed partial record ApiDescription(
    JsonObject Document, IReadOnlyDictionary<string, JsonTypeInfo> Types, IReadOnlySet<string> Routes)
{
    private const string DocumentName = "contract";

    /// <summary>
    /// Bodies an endpoint reads itself, so ASP.NET Core does not know them. Said here and not with <c>Accepts</c> in the API:
    /// there it would also refuse other content types, before the endpoint and its rate limit.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Type> BodiesReadByHand = new Dictionary<string, Type>
    {
        ["POST /api/client-errors"] = typeof(ClientErrorRequest),
    };

    public static async Task<ApiDescription> ReadAsync(CancellationToken cancellationToken)
    {
        var types = new ConcurrentDictionary<string, JsonTypeInfo>(StringComparer.Ordinal);
        await using var factory = new ApiFactory(UnreachablePostgres.ConnectionString(), configure: builder => builder.ConfigureTestServices(services =>
        {
            services.AddOpenApi(DocumentName, options => options.CreateSchemaReferenceId = type => NameOf(type, types));
            services.PostConfigure<HttpJsonOptions>(options => MakeReadable(options.SerializerOptions));
            services.AddSingleton<IApiDescriptionProvider, HandReadBodies>();
        }));
        var document = await factory.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentName)
            .GetOpenApiDocumentAsync(cancellationToken);
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, cancellationToken);
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().SelectMany(NamesOf);
        return new ApiDescription(JsonNode.Parse(json)!.AsObject(), types, routes.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// The host keeps its JSON settings (camelCase, the names of the enums) but for two that the generator cannot see through:
    /// the converter that refuses a NUL character hides that a text is a text, and a number the API would also read from a text
    /// is a number for a client. The host serves no request.
    /// </summary>
    private static void MakeReadable(JsonSerializerOptions json)
    {
        foreach (var converter in json.Converters.Where(converter => converter.CanConvert(typeof(string))).ToList())
        {
            json.Converters.Remove(converter);
        }

        json.NumberHandling = JsonNumberHandling.Strict;
    }

    /// <summary>The generator would silently make one schema of two records with the same name in different namespaces.</summary>
    private static string? NameOf(JsonTypeInfo type, ConcurrentDictionary<string, JsonTypeInfo> types)
    {
        if (OpenApiOptions.CreateDefaultSchemaReferenceId(type) is not { } name)
        {
            return null;
        }

        var own = Nullable.GetUnderlyingType(type.Type) is { } underlying ? type.Options.GetTypeInfo(underlying) : type;
        var known = types.GetOrAdd(name, own);
        return known.Type == own.Type
            ? name
            : throw new InvalidOperationException($"{known.Type} and {own.Type} would share the name {name} in the contract: rename one of them.");
    }

    private static IEnumerable<string> NamesOf(RouteEndpoint endpoint)
    {
        var path = "/" + RouteConstraint().Replace(endpoint.RoutePattern.RawText ?? string.Empty, "{$1}").Trim('/');
        return (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"]).Select(method => $"{method} {path}");
    }

    [GeneratedRegex(@"\{(\w+)[^}]*\}")]
    private static partial Regex RouteConstraint();

    private sealed class HandReadBodies : IApiDescriptionProvider
    {
        public int Order => 0;

        public void OnProvidersExecuting(ApiDescriptionProviderContext context)
        {
        }

        public void OnProvidersExecuted(ApiDescriptionProviderContext context)
        {
            foreach (var (route, record) in BodiesReadByHand)
            {
                var endpoint = context.Results.SingleOrDefault(endpoint => $"{endpoint.HttpMethod} /{endpoint.RelativePath}" == route)
                    ?? throw new InvalidOperationException($"There is no {route} any more: change {nameof(BodiesReadByHand)}.");
                endpoint.ParameterDescriptions.Add(
                    new ApiParameterDescription { Name = "body", Source = BindingSource.Body, Type = record, IsRequired = true });
            }
        }
    }
}
