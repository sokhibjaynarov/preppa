using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Oshpazim.Infrastructure.Persistence.Conventions;

/// <summary>Enums are stored as snake_case text: <c>OnTheWay</c> becomes <c>on_the_way</c>.</summary>
public static class SnakeCaseEnum
{
    public static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }

    public static IReadOnlyList<string> Values(Type enumType) =>
        Enum.GetNames(enumType).Select(ToSnakeCase).ToArray();

    /// <summary>SQL for a CHECK constraint allowing exactly the enum's values.</summary>
    public static string CheckSql(string column, Type enumType) =>
        $"{column} IN ({string.Join(", ", Values(enumType).Select(value => $"'{value}'"))})";

    public static ValueConverter CreateConverter(Type enumType) =>
        (ValueConverter)Activator.CreateInstance(typeof(SnakeCaseEnumConverter<>).MakeGenericType(enumType))!;

    private sealed class SnakeCaseEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
        value => ToDatabase[value],
        value => FromDatabase[value])
        where TEnum : struct, Enum
    {
        private static readonly Dictionary<TEnum, string> ToDatabase =
            Enum.GetValues<TEnum>().ToDictionary(value => value, value => ToSnakeCase(value.ToString()));

        private static readonly Dictionary<string, TEnum> FromDatabase =
            ToDatabase.ToDictionary(pair => pair.Value, pair => pair.Key);
    }
}
