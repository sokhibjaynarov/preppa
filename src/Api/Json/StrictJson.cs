using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Preppa.Api.Json;

/// <summary>
/// What no request body may hold, refused while it is read, so every endpoint answers 400 without a check of its own:
/// null in a list in place of a line, a dish or a text, and a NUL character in a text (PostgreSQL cannot store it).
/// </summary>
internal static class StrictJson
{
    public static void Apply(JsonSerializerOptions options)
    {
        options.Converters.Add(new TextConverter());
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(RefuseNullElements);
    }

    /// <summary>A list of ids refuses null already: the reader cannot turn it into a number.</summary>
    private static void RefuseNullElements(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Enumerable || type.ElementType is not { IsValueType: false })
        {
            return;
        }

        type.OnDeserialized = list =>
        {
            if (list is IEnumerable elements && elements.Cast<object?>().Contains(null))
            {
                throw new JsonException("A list holds null.");
            }
        };
    }

    private sealed class TextConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString();
            return text?.Contains('\0') == true ? throw new JsonException("A text holds a NUL character.") : text;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}
