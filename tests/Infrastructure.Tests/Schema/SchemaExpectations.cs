namespace Oshpazim.Infrastructure.Tests.Schema;

public sealed record UniqueIndex(string Table, string Columns, string? Predicate, bool NullsNotDistinct);

public sealed record SpecIndex(string Table, string[] LeadingColumns);

/// <summary>The schema SPEC "Ma'lumotlar modeli" requires, as the database must report it.</summary>
public static class SchemaExpectations
{
    public static readonly string[] Tables =
    [
        "users", "admin_users", "plans", "settings", "invites", "broadcasts",
        "cooks", "cook_bots", "tg_groups", "offices", "cook_customers",
        "message_templates", "bot_errors", "events", "audit_log",
    ];

    /// <summary>Money in whole so'm: every one of these is bigint.</summary>
    public static readonly string[] MoneyColumns =
    [
        "plans.monthly_price", "plans.per_order_price",
        "offices.delivery_fee", "cook_customers.credit_limit",
    ];

    /// <summary>The only calendar-date (date) columns.</summary>
    public static readonly string[] DateColumns = [];

    /// <summary>The only time-of-day (time without time zone) columns.</summary>
    public static readonly string[] TimeColumns = ["cooks.default_deadline"];

    /// <summary>The only double precision columns (coordinates, never money).</summary>
    public static readonly string[] FloatColumns = ["offices.lat", "offices.lng"];

    public static readonly UniqueIndex[] UniqueIndexes =
    [
        new("users", "telegram_user_id", null, false),
        new("admin_users", "user_id", null, false),
        new("invites", "token", null, false),
        new("cook_bots", "bot_id", null, false),
        new("cook_customers", "cook_id, user_id", null, false),
        new("tg_groups", "cook_bot_id, chat_id", null, false),
        new("message_templates", "key, lang, cook_id", null, true),

        // UNIQUE (id, cook_id): targets of composite foreign keys between cook-owned tables.
        new("cook_bots", "id, cook_id", null, false),
        new("tg_groups", "id, cook_id", null, false),
        new("offices", "id, cook_id", null, false),
        new("cook_customers", "id, cook_id", null, false),
    ];

    /// <summary>SPEC "Indekslar": an index must start with these columns.</summary>
    public static readonly SpecIndex[] SpecIndexes =
    [
        new("events", ["cook_id", "created_at"]),
    ];
}
