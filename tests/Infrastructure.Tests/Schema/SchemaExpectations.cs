namespace Oshpazim.Infrastructure.Tests.Schema;

public sealed record UniqueIndex(string Table, string Columns, string? Predicate, bool NullsNotDistinct);

public sealed record SpecIndex(string Table, string[] LeadingColumns);

/// <summary>The schema SPEC "Ma'lumotlar modeli" requires, as the database must report it.</summary>
public static class SchemaExpectations
{
    public static readonly string[] Tables =
    [
        "users", "admin_users", "plans", "settings", "invites", "broadcasts",
    ];

    /// <summary>Money in whole so'm: every one of these is bigint.</summary>
    public static readonly string[] MoneyColumns =
    [
        "plans.monthly_price", "plans.per_order_price",
    ];

    /// <summary>The only calendar-date (date) columns.</summary>
    public static readonly string[] DateColumns = [];

    /// <summary>The only time-of-day (time without time zone) columns.</summary>
    public static readonly string[] TimeColumns = [];

    /// <summary>The only double precision columns (coordinates, never money).</summary>
    public static readonly string[] FloatColumns = [];

    public static readonly UniqueIndex[] UniqueIndexes =
    [
        new("users", "telegram_user_id", null, false),
        new("admin_users", "user_id", null, false),
        new("invites", "token", null, false),
    ];

    /// <summary>SPEC "Indekslar": an index must start with these columns.</summary>
    public static readonly SpecIndex[] SpecIndexes = [];
}
