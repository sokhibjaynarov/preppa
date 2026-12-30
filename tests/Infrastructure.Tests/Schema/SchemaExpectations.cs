namespace Preppa.Infrastructure.Tests.Schema;

public sealed record UniqueIndex(string Table, string Columns, string? Predicate, bool NullsNotDistinct);

public sealed record SpecIndex(string Table, string[] LeadingColumns);

public sealed record PartialIndex(string Table, string Columns, string Predicate);

/// <summary>The schema SPEC "Ma'lumotlar modeli" requires, as the database must report it.</summary>
public static class SchemaExpectations
{
    public static readonly string[] Tables =
    [
        "users", "admin_users", "phone_verification_requests", "plans", "settings", "invites", "broadcasts",
        "cooks", "cook_bots", "tg_groups", "group_addresses", "addresses", "cook_customers",
        "cook_registrations", "bot_creation_requests", "group_link_tokens", "cook_bot_setup_steps",
        "message_templates", "bot_errors", "telegram_updates", "outbox_messages", "events", "audit_log",
        "dishes", "daily_menus", "daily_menu_items", "menu_posts", "orders", "order_items",
        "legacy_bonus_rules", "legacy_bonus_applications", "payments", "ledger_entries", "invoices", "courier_links",
        "alert_throttles", "location_requests", "impersonation_sessions", "webhook_checks",

        // Step 17: sets, their composition, and a set's composition copied onto a menu row.
        "dish_sets", "dish_set_items", "daily_menu_set_items",
        "payment_receipts", "receipt_deletions",

        // Step 19: one delivery terms row per cook (the bonus tables stay one release as legacy_*).
        "delivery_terms",

        // Cook bonuses (2026-12-16): the catalog, the bonuses of a menu row, and an order line's copy of them.
        "bonus_items", "menu_item_bonuses", "order_item_bonuses",

        // Step 19c: the WLCM orders of a cook's invoice.
        "invoice_payment_orders",

        // 21-qadam: a cook's public site and the names it had before.
        "cook_sites", "cook_site_old_slugs",

        // 21-qadam: the sites' carts on their way to Telegram, and what a site counts a day.
        "web_carts", "cook_site_days",
    ];

    /// <summary>Money in whole so'm: every one of these is bigint.</summary>
    public static readonly string[] MoneyColumns =
    [
        "plans.monthly_price", "plans.per_order_price",
        "delivery_terms.fixed_fee", "delivery_terms.base_fee", "delivery_terms.per_km_fee", "delivery_terms.free_from_subtotal",
        "dishes.price", "daily_menu_items.price", "dish_sets.price",
        "orders.subtotal", "orders.delivery_fee", "orders.discount", "orders.total",
        "order_items.unit_price", "order_items.line_total",
        "legacy_bonus_applications.amount", "ledger_entries.amount", "payments.amount", "invoices.amount", "invoices.monthly_price", "invoices.per_order_price",
        "payment_receipts.amount_at_upload", "payment_receipts.confirmed_amount",
        "invoice_payment_orders.amount",
        "v_cook_daily_stats.gmv",
    ];

    /// <summary>Step 19: distances in km to 0.1 (numeric, never money): the only numeric columns.</summary>
    public static readonly string[] KmColumns =
        ["orders.delivery_km", "delivery_terms.max_radius_km", "delivery_terms.free_within_km"];

    /// <summary>The only calendar-date (date) columns.</summary>
    public static readonly string[] DateColumns =
    [
        "daily_menus.date", "invoices.period_start", "invoices.period_end", "v_cook_daily_stats.date",
        "cook_site_days.date",
    ];

    /// <summary>The only time-of-day (time without time zone) columns.</summary>
    public static readonly string[] TimeColumns = ["cooks.default_deadline", "cooks.default_delivery_from", "cooks.default_delivery_to"];

    /// <summary>The only double precision columns (coordinates, never money).</summary>
    public static readonly string[] FloatColumns =
        [
            "addresses.lat", "addresses.lng", "location_requests.lat", "location_requests.lng",
            "delivery_terms.kitchen_lat", "delivery_terms.kitchen_lng", "delivery_terms.pickup_lat", "delivery_terms.pickup_lng",
        ];

    public static readonly UniqueIndex[] UniqueIndexes =
    [
        new("users", "telegram_user_id", null, false),
        new("admin_users", "user_id", null, false),
        new("phone_verification_requests", "user_id, bot_id", null, false),
        new("location_requests", "user_id, bot_id", null, false),

        // Step 9: a repeated "save" of a new address creates one row. A dish, a set and a cook made in the panel: the same.
        new("addresses", "cook_id, client_request_id", "client_request_id IS NOT NULL", false),
        new("dishes", "cook_id, client_request_id", "client_request_id IS NOT NULL", false),
        new("dish_sets", "cook_id, client_request_id", "client_request_id IS NOT NULL", false),
        new("cooks", "client_request_id", "client_request_id IS NOT NULL", false),
        new("invites", "token", null, false),

        // Cook handover PR2: one open handover link per cook.
        new("invites", "cook_id", "type = 'cook_handover'::text AND used_at IS NULL", false),
        new("cook_bots", "bot_id", null, false),
        new("cook_bots", "cook_id", null, false),
        new("cook_registrations", "user_id", null, false),
        new("group_link_tokens", "token", null, false),
        new("cook_bot_setup_steps", "cook_bot_id, kind", null, false),
        new("cook_customers", "cook_id, user_id", null, false),
        new("tg_groups", "cook_bot_id, chat_id", null, false),
        new("group_addresses", "group_id, address_id", null, false),
        new("message_templates", "key, lang, cook_id", null, true),
        new("menu_posts", "menu_id, group_id", null, false),
        new("orders", "client_request_id", null, false),
        new("orders", "menu_id, cook_customer_id", "status <> 'cancelled'::text", false),
        new("daily_menus", "cook_id, date", "status <> 'cancelled'::text", false),
        new("invoices", "cook_id, period_start", null, false),

        // Step 17: one row per dish and per set on a menu (a hidden portion row is promoted in place); a dish once per set.
        new("daily_menu_items", "menu_id, dish_id", "dish_id IS NOT NULL", false),
        new("daily_menu_items", "menu_id, set_id", "set_id IS NOT NULL", false),
        new("dish_set_items", "set_id, dish_id", null, false),
        new("daily_menu_set_items", "menu_item_id, dish_id", null, false),

        // Step 11: plan names are unique ignoring case.
        new("plans", "lower(name)", null, false),
        new("courier_links", "token", null, false),

        // Step 14: an impersonation code is exchanged once; its hash is unique.
        new("impersonation_sessions", "code_hash", null, false),

        // Step 7: a second close or a double "To'landi" cannot charge or pay twice.
        new("ledger_entries", "order_id", "type = 'order_charge'::text", false),

        // Step 10: a partial payment puts several payment entries on one order, one per payment.
        new("ledger_entries", "payment_id, order_id", "type = 'payment'::text AND order_id IS NOT NULL", false),

        // Step 10: a repeated "To'lovni belgilash" creates one payment.
        new("payments", "cook_id, client_request_id", "client_request_id IS NOT NULL", false),

        // Step 13: an order has at most one courier-entered (pending) cash payment; a correction updates it.
        new("payments", "order_id", "status = 'pending'::text", false),
        new("legacy_bonus_applications", "rule_id, order_id", null, false),

        // Step 19: one delivery terms row per cook.
        new("delivery_terms", "cook_id", null, false),
        new("outbox_messages", "alert_key, chat_id", "alert_key IS NOT NULL", false),

        // Step 16: one live (pending or confirmed) receipt per order; a repeated upload creates one row; an R2 object
        // is queued for deletion once.
        new("payment_receipts", "order_id", "status = ANY (ARRAY['pending'::text, 'confirmed'::text])", false),
        new("payment_receipts", "cook_id, client_request_id", null, false),
        new("payment_receipts", "object_key", null, false),
        new("receipt_deletions", "object_key", null, false),

        // Step 19c: one live WLCM order per invoice; external_id is unique within the WLCM partner; the webhook finds an order by WLCM's id.
        new("invoice_payment_orders", "invoice_id", "status = ANY (ARRAY['creating'::text, 'open'::text])", false),
        new("invoice_payment_orders", "external_id", null, false),
        new("invoice_payment_orders", "wlcm_order_id", null, false),

        // 21-qadam: one site per cook, a name once; an old name is never another cook's.
        new("cook_sites", "cook_id", null, false),
        new("cook_sites", "slug", null, false),
        new("cook_site_old_slugs", "slug", null, false),
        new("web_carts", "token", null, false),
        new("web_carts", "cook_id, client_request_id", null, false),
        new("cook_site_days", "cook_id, date", null, false),

        // Required by REFRESH MATERIALIZED VIEW CONCURRENTLY.
        new("v_cook_daily_stats", "cook_id, date", null, false),

        // UNIQUE (id, cook_id): targets of composite foreign keys between cook-owned tables.
        new("cook_bots", "id, cook_id", null, false),
        new("tg_groups", "id, cook_id", null, false),
        new("addresses", "id, cook_id", null, false),
        new("cook_customers", "id, cook_id", null, false),
        new("dishes", "id, cook_id", null, false),
        new("invoices", "id, cook_id", null, false),
        new("dish_sets", "id, cook_id", null, false),
        new("daily_menus", "id, cook_id", null, false),
        new("daily_menu_items", "id, cook_id", null, false),
        new("orders", "id, cook_id", null, false),
        new("legacy_bonus_rules", "id, cook_id", null, false),
        new("payments", "id, cook_id", null, false),
        new("courier_links", "id, cook_id", null, false),
        new("bonus_items", "id, cook_id", null, false),
        new("order_items", "id, cook_id", null, false),

        // Cook bonuses: one name per cook ignoring case (archived too); a bonus once per menu row and per order line.
        new("bonus_items", "cook_id, lower(name)", null, false),
        new("menu_item_bonuses", "menu_item_id, bonus_item_id", null, false),
        new("order_item_bonuses", "order_item_id, bonus_item_id", null, false),
    ];

    /// <summary>SPEC "Indekslar": an index must start with these columns.</summary>
    public static readonly SpecIndex[] SpecIndexes =
    [
        new("events", ["cook_id", "created_at"]),
        new("orders", ["cook_id", "created_at"]),
        new("orders", ["menu_id"]),
        new("daily_menus", ["status", "deadline_at"]),
        new("ledger_entries", ["cook_customer_id"]),

        // Step 10: a customer's payment history, newest first.
        new("payments", ["cook_customer_id", "created_at"]),

        // A cook's lists. The unique index of the request id starts with cook_id too, but a partial one does not serve them.
        new("dishes", ["cook_id"]),
        new("dish_sets", ["cook_id"]),
        new("addresses", ["cook_id"]),

        // Step 16: an order's receipts; PurgeExpiredReceipts by age; the deletion queue by due time.
        new("payment_receipts", ["order_id"]),
        new("payment_receipts", ["created_at"]),
        new("receipt_deletions", ["next_attempt_at"]),
    ];

    /// <summary>Non-unique partial indexes, each serving one lookup over a subset of rows.</summary>
    public static readonly PartialIndex[] PartialIndexes =
    [
        // Profile merge: the active phone customers with a given (E.164) phone.
        new("users", "phone", "telegram_user_id IS NULL AND deleted_at IS NULL"),

        // Outbox sender: what is still to be sent, by due time.
        new("outbox_messages", "next_attempt_at", "sent_at IS NULL AND failed_at IS NULL"),

        // Monitoring: messages given up in the last 24 hours.
        new("outbox_messages", "failed_at", "failed_at IS NOT NULL"),

        // The statistics view and the customer list: a menu's live orders, with what they add up in the index itself.
        new("orders", "menu_id, cook_id", "status <> 'cancelled'::text"),

        // Step 11: overdue invoices (dashboard, TrialAndDueChecks), by due time.
        new("invoices", "due_at", "status = 'pending'::text"),

        // Step 12: the cook's reports — money in (payments) and out (refunds) of a cook over a period.
        new("ledger_entries", "cook_id, created_at", "type = ANY (ARRAY['payment'::text, 'refund'::text])"),
    ];
}
