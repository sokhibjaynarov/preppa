using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Oshpazim.Domain.Cooks;
using Oshpazim.Infrastructure.Persistence.Conventions;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Oshpazim.Api.Tests;

public sealed class JsonOptionsTests(ApiPostgresFixture fixture)
{
    /// <summary>API JSON writes and reads enums as the same snake_case text the database stores.</summary>
    [Fact]
    public void Json_EnumValues_MatchDatabaseValues()
    {
        var options = fixture.Services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
        var enumTypes = typeof(CookBotStatus).Assembly.GetTypes().Where(type => type.IsEnum).ToArray();
        Assert.NotEmpty(enumTypes);

        foreach (var enumType in enumTypes)
        {
            foreach (var value in Enum.GetValues(enumType))
            {
                var expected = SnakeCaseEnum.ToSnakeCase(value.ToString()!);

                var json = JsonSerializer.Serialize(value, enumType, options);

                Assert.Equal($"\"{expected}\"", json);
                Assert.Equal(value, JsonSerializer.Deserialize(json, enumType, options));
            }
        }
    }

    [Fact]
    public void Json_RejectsNumericEnumValues()
    {
        var options = fixture.Services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CookBotStatus>("1", options));
    }
}
