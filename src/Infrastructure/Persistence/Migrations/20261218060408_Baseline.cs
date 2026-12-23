using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The first migration: in one step, what the fifty migrations of 2026-12-03 to 2026-12-18 left behind in an empty
    /// database. Every table, constraint and index, the statistics view and the standard bot texts. The fifty themselves
    /// are in the repository's history, up to commit 4b06e76.
    /// </summary>
    /// <remarks>
    /// <para>
    /// THE ID IS NEVER EDITED. It is <c>20261218060408_WlcmInvoicePayments</c> (<see cref="Id"/>, and the attribute in the
    /// Designer file), whatever this class and its file are called: the id of the last of the fifty. Production and the
    /// test server have it in <c>__EFMigrationsHistory</c>, so for them nothing here is pending; with any other id they
    /// would run this on a database that has it all. Their rows of the other forty-nine stay as well: EF ignores the ids
    /// it does not know.
    /// </para>
    /// <para>
    /// Nothing else here is edited either, because those databases would never get the change. A change of the schema or
    /// of a standard text is a new migration.
    /// </para>
    /// <para>
    /// A new database equals production's, so two things here differ from what the model alone would give: the
    /// columns are in the order they were added, and ten of them have a default that only the database knows
    /// (<c>cooks.notify_each_order</c>, <c>daily_menus.sell_mode</c>, <c>invoices.monthly_price</c>,
    /// <c>invoices.order_count</c>, <c>invoices.per_order_price</c>, <c>menu_posts.attempts</c>,
    /// <c>menu_posts.has_photo</c>, <c>orders.customer_pays_driver</c>, <c>orders.fulfillment</c>,
    /// <c>tg_groups.language</c>), left there when the column was added to a table with rows.
    /// </para>
    /// </remarks>
    public partial class Baseline : Migration
    {
        /// <summary>The id production already has in its history. Never edited (see the remarks).</summary>
        public const string Id = "20261218060408_WlcmInvoicePayments";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_throttles",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_throttles", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    chat_id = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    failure_alert = table.Column<string>(type: "jsonb", nullable: true),
                    alert_key = table.Column<string>(type: "text", nullable: true),
                    fallback_bot_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plans",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "text", nullable: false),
                    monthly_price = table.Column<long>(type: "bigint", nullable: false),
                    per_order_price = table.Column<long>(type: "bigint", nullable: false),
                    trial_days = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plans", x => x.id);
                    table.CheckConstraint("ck_plans_monthly_price_non_negative", "monthly_price >= 0");
                    table.CheckConstraint("ck_plans_name_not_blank", "btrim(name) <> ''");
                    table.CheckConstraint("ck_plans_per_order_price_non_negative", "per_order_price >= 0");
                    table.CheckConstraint("ck_plans_trial_days_non_negative", "trial_days >= 0");
                });

            migrationBuilder.CreateTable(
                name: "receipt_deletions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    object_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receipt_deletions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "telegram_updates",
                columns: table => new
                {
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    update_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_telegram_updates", x => new { x.bot_id, x.update_id });
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    telegram_user_id = table.Column<long>(type: "bigint", nullable: true),
                    first_name = table.Column<string>(type: "text", nullable: false),
                    username = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    language = table.Column<string>(type: "text", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                    table.CheckConstraint("ck_users_language", "language IN ('uz', 'ru', 'en')");
                    table.CheckConstraint("ck_users_phone_e164", "phone ~ '^\\+[1-9][0-9]{7,14}$'");
                    table.CheckConstraint("ck_users_telegram_or_phone", "telegram_user_id IS NOT NULL OR phone IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "admin_users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_admin_users", x => x.id);
                    table.CheckConstraint("ck_admin_users_role", "role IN ('owner', 'support')");
                    table.ForeignKey(
                        name: "fk_admin_users_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_registrations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    step = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: true),
                    invite_token = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    district = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    handover_invite_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_registrations", x => x.id);
                    table.CheckConstraint("ck_cook_registrations_phone_e164", "phone IS NULL OR phone ~ '^\\+[1-9][0-9]{7,14}$'");
                    table.CheckConstraint("ck_cook_registrations_step", "step IN ('name', 'phone', 'district', 'photo', 'handover_phone')");
                    table.ForeignKey(
                        name: "fk_cook_registrations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cooks",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    owner_user_id = table.Column<long>(type: "bigint", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    photo_key = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    district = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    trial_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    plan_id = table.Column<long>(type: "bigint", nullable: true),
                    source = table.Column<string>(type: "text", nullable: true),
                    work_days = table.Column<int[]>(type: "integer[]", nullable: false),
                    default_deadline = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    payment_details = table.Column<string>(type: "jsonb", nullable: true),
                    last_active_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    photo_file_id = table.Column<string>(type: "text", nullable: true),
                    default_delivery_from = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    default_delivery_to = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    notify_each_order = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cooks", x => x.id);
                    table.CheckConstraint("ck_cooks_status", "status IN ('trial', 'active', 'past_due', 'suspended', 'churned')");
                    table.ForeignKey(
                        name: "fk_cooks_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cooks_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "location_requests",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lat = table.Column<double>(type: "double precision", nullable: true),
                    lng = table.Column<double>(type: "double precision", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_location_requests", x => x.id);
                    table.CheckConstraint("ck_location_requests_point_pair", "(lat IS NULL) = (lng IS NULL)");
                    table.CheckConstraint("ck_location_requests_point_range", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "fk_location_requests_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "phone_verification_requests",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_phone_verification_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_phone_verification_requests_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "broadcasts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    text = table.Column<string>(type: "text", nullable: false),
                    audience = table.Column<string>(type: "jsonb", nullable: false),
                    sent_count = table.Column<int>(type: "integer", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    recipient_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'draft'"),
                    tested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tested_text_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_broadcasts", x => x.id);
                    table.CheckConstraint("ck_broadcasts_failed_count_non_negative", "failed_count >= 0");
                    table.CheckConstraint("ck_broadcasts_recipient_count_non_negative", "recipient_count >= 0");
                    table.CheckConstraint("ck_broadcasts_sent_count_non_negative", "sent_count >= 0");
                    table.CheckConstraint("ck_broadcasts_status", "status IN ('draft', 'sending', 'sent')");
                    table.ForeignKey(
                        name: "fk_broadcasts_admin_users_created_by",
                        column: x => x.created_by,
                        principalTable: "admin_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "bonus_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    photo_key = table.Column<string>(type: "text", nullable: true),
                    archived = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bonus_items", x => x.id);
                    table.UniqueConstraint("ak_bonus_items_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_bonus_items_name_length", "char_length(name) BETWEEN 1 AND 30");
                    table.ForeignKey(
                        name: "fk_bonus_items_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bot_creation_requests",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    creator_telegram_id = table.Column<long>(type: "bigint", nullable: false),
                    suggested_username = table.Column<string>(type: "text", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bot_creation_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_bot_creation_requests_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bot_errors",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    chat_id = table.Column<long>(type: "bigint", nullable: true),
                    method = table.Column<string>(type: "text", nullable: false),
                    error_code = table.Column<int>(type: "integer", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bot_errors", x => x.id);
                    table.ForeignKey(
                        name: "fk_bot_errors_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_bots",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    username = table.Column<string>(type: "text", nullable: false),
                    token_encrypted = table.Column<byte[]>(type: "bytea", nullable: false),
                    webhook_secret = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    profile_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    has_main_web_app = table.Column<bool>(type: "boolean", nullable: true),
                    cook_chat_access = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    cook_chat_access_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cook_start_hint_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_bots", x => x.id);
                    table.UniqueConstraint("ak_cook_bots_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_cook_bots_status", "status IN ('active', 'token_revoked', 'disabled')");
                    table.ForeignKey(
                        name: "fk_cook_bots_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "daily_menus",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    deadline_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivery_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    delivery_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    publish_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    close_failures = table.Column<int>(type: "integer", nullable: false),
                    last_close_error = table.Column<string>(type: "text", nullable: true),
                    cook_reminder_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    customer_reminder_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sell_mode = table.Column<string>(type: "text", nullable: false, defaultValue: "separate")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_menus", x => x.id);
                    table.UniqueConstraint("ak_daily_menus_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_daily_menus_close_failures_non_negative", "close_failures >= 0");
                    table.CheckConstraint("ck_daily_menus_sell_mode", "sell_mode IN ('separate', 'sets', 'mixed')");
                    table.CheckConstraint("ck_daily_menus_status", "status IN ('draft', 'scheduled', 'open', 'closed', 'delivered', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_daily_menus_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_terms",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    mode = table.Column<string>(type: "text", nullable: false),
                    fixed_fee = table.Column<long>(type: "bigint", nullable: false),
                    base_fee = table.Column<long>(type: "bigint", nullable: false),
                    per_km_fee = table.Column<long>(type: "bigint", nullable: false),
                    max_radius_km = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    kitchen_lat = table.Column<double>(type: "double precision", nullable: true),
                    kitchen_lng = table.Column<double>(type: "double precision", nullable: true),
                    free_from_subtotal = table.Column<long>(type: "bigint", nullable: true),
                    free_from_portions = table.Column<int>(type: "integer", nullable: true),
                    free_within_km = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    pickup_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    pickup_text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    pickup_landmark = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    pickup_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    pickup_lat = table.Column<double>(type: "double precision", nullable: true),
                    pickup_lng = table.Column<double>(type: "double precision", nullable: true),
                    configured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_terms", x => x.id);
                    table.CheckConstraint("ck_delivery_terms_fees", "fixed_fee BETWEEN 0 AND 1000000 AND base_fee BETWEEN 0 AND 1000000 AND per_km_fee BETWEEN 0 AND 100000");
                    table.CheckConstraint("ck_delivery_terms_free_from", "(free_from_subtotal IS NULL OR free_from_subtotal >= 1) AND (free_from_portions IS NULL OR free_from_portions BETWEEN 1 AND 1000)");
                    table.CheckConstraint("ck_delivery_terms_kitchen_pair", "(kitchen_lat IS NULL) = (kitchen_lng IS NULL)");
                    table.CheckConstraint("ck_delivery_terms_kitchen_range", "kitchen_lat BETWEEN -90 AND 90 AND kitchen_lng BETWEEN -180 AND 180");
                    table.CheckConstraint("ck_delivery_terms_kitchen_required", "(mode <> 'distance' AND free_within_km IS NULL) OR kitchen_lat IS NOT NULL");
                    table.CheckConstraint("ck_delivery_terms_km", "(max_radius_km IS NULL OR max_radius_km BETWEEN 0.5 AND 100) AND (free_within_km IS NULL OR free_within_km BETWEEN 0.5 AND 100)");
                    table.CheckConstraint("ck_delivery_terms_mode", "mode IN ('free', 'fixed', 'distance', 'taxi')");
                    table.CheckConstraint("ck_delivery_terms_pickup_pair", "(pickup_lat IS NULL) = (pickup_lng IS NULL)");
                    table.CheckConstraint("ck_delivery_terms_pickup_range", "pickup_lat BETWEEN -90 AND 90 AND pickup_lng BETWEEN -180 AND 180");
                    table.CheckConstraint("ck_delivery_terms_pickup_text", "NOT pickup_enabled OR btrim(coalesce(pickup_text, '')) <> ''");
                    table.ForeignKey(
                        name: "fk_delivery_terms_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dish_sets",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    price = table.Column<long>(type: "bigint", nullable: false),
                    photo_key = table.Column<string>(type: "text", nullable: true),
                    default_limit = table.Column<int>(type: "integer", nullable: true),
                    archived = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dish_sets", x => x.id);
                    table.UniqueConstraint("ak_dish_sets_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_dish_sets_default_limit_positive", "default_limit > 0");
                    table.CheckConstraint("ck_dish_sets_name_length", "char_length(name) BETWEEN 1 AND 80");
                    table.CheckConstraint("ck_dish_sets_price_positive", "price >= 1");
                    table.ForeignKey(
                        name: "fk_dish_sets_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dishes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    category = table.Column<string>(type: "text", nullable: false),
                    price = table.Column<long>(type: "bigint", nullable: false),
                    photo_key = table.Column<string>(type: "text", nullable: true),
                    default_limit = table.Column<int>(type: "integer", nullable: true),
                    archived = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dishes", x => x.id);
                    table.UniqueConstraint("ak_dishes_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_dishes_category", "category IN ('first_course', 'second_course', 'salad', 'drink', 'dessert', 'other')");
                    table.CheckConstraint("ck_dishes_default_limit_positive", "default_limit > 0");
                    table.CheckConstraint("ck_dishes_price_non_negative", "price >= 0");
                    table.ForeignKey(
                        name: "fk_dishes_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: true),
                    type = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.id);
                    table.CheckConstraint("ck_events_type", "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked', 'receipt_uploaded', 'receipt_confirmed', 'receipt_rejected')");
                    table.ForeignKey(
                        name: "fk_events_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_events_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "group_link_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    token = table.Column<string>(type: "text", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_link_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_group_link_tokens_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "impersonation_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    admin_user_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    admin_role = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    can_write = table.Column<bool>(type: "boolean", nullable: false),
                    code_hash = table.Column<string>(type: "text", nullable: false),
                    code_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    code_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_impersonation_sessions", x => x.id);
                    table.CheckConstraint("ck_impersonation_sessions_admin_role", "admin_role IN ('owner', 'support')");
                    table.CheckConstraint("ck_impersonation_sessions_reason_length", "length(reason) BETWEEN 3 AND 500");
                    table.ForeignKey(
                        name: "fk_impersonation_sessions_admin_users_admin_user_id",
                        column: x => x.admin_user_id,
                        principalTable: "admin_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_impersonation_sessions_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invites",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    type = table.Column<string>(type: "text", nullable: false),
                    token = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    used_by = table.Column<long>(type: "bigint", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    expected_phone = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invites", x => x.id);
                    table.CheckConstraint("ck_invites_cook_id", "(type = 'cook_handover') = (cook_id IS NOT NULL)");
                    table.CheckConstraint("ck_invites_expected_phone", "expected_phone IS NULL OR (type = 'cook_handover' AND expected_phone ~ '^\\+[1-9][0-9]{7,14}$')");
                    table.CheckConstraint("ck_invites_type", "type IN ('cook', 'admin', 'cook_handover')");
                    table.ForeignKey(
                        name: "fk_invites_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invites_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invites_users_used_by",
                        column: x => x.used_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    period_start = table.Column<DateOnly>(type: "date", nullable: false),
                    period_end = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    method = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    monthly_price = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    order_count = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    per_order_price = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    plan_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoices", x => x.id);
                    table.UniqueConstraint("ak_invoices_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_invoices_amount_non_negative", "amount >= 0");
                    table.CheckConstraint("ck_invoices_method", "method IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");
                    table.CheckConstraint("ck_invoices_monthly_price_non_negative", "monthly_price >= 0");
                    table.CheckConstraint("ck_invoices_order_count_non_negative", "order_count >= 0");
                    table.CheckConstraint("ck_invoices_paid_consistent", "(status = 'paid') = (paid_at IS NOT NULL) AND (status = 'paid') = (method IS NOT NULL)");
                    table.CheckConstraint("ck_invoices_per_order_price_non_negative", "per_order_price >= 0");
                    table.CheckConstraint("ck_invoices_period_order", "period_end > period_start");
                    table.CheckConstraint("ck_invoices_status", "status IN ('pending', 'paid', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_invoices_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoices_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "message_templates",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    key = table.Column<string>(type: "text", nullable: false),
                    lang = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_message_templates", x => x.id);
                    table.CheckConstraint("ck_message_templates_lang", "lang IN ('uz', 'ru', 'en')");
                    table.ForeignKey(
                        name: "fk_message_templates_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "webhook_checks",
                columns: table => new
                {
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    pending_update_count = table.Column<int>(type: "integer", nullable: false),
                    last_error_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error_message = table.Column<string>(type: "text", nullable: true),
                    url_matches = table.Column<bool>(type: "boolean", nullable: false),
                    check_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_checks", x => x.bot_id);
                    table.CheckConstraint("ck_webhook_checks_pending_non_negative", "pending_update_count >= 0");
                    table.ForeignKey(
                        name: "fk_webhook_checks_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_bot_setup_steps",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_bot_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_bot_setup_steps", x => x.id);
                    table.CheckConstraint("ck_cook_bot_setup_steps_kind", "kind IN ('webhook', 'name', 'description', 'short_description', 'photo', 'commands', 'menu_button', 'settings')");
                    table.ForeignKey(
                        name: "fk_cook_bot_setup_steps_cook_bots_cook_bot_id_cook_id",
                        columns: x => new { x.cook_bot_id, x.cook_id },
                        principalTable: "cook_bots",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_bot_setup_steps_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tg_groups",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_bot_id = table.Column<long>(type: "bigint", nullable: false),
                    chat_id = table.Column<long>(type: "bigint", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    member_count = table.Column<int>(type: "integer", nullable: true),
                    bot_status = table.Column<string>(type: "text", nullable: false),
                    bot_removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    language = table.Column<string>(type: "text", nullable: false, defaultValue: "uz")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tg_groups", x => x.id);
                    table.UniqueConstraint("ak_tg_groups_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_tg_groups_bot_status", "bot_status IN ('member', 'administrator', 'restricted', 'left', 'kicked')");
                    table.CheckConstraint("ck_tg_groups_language", "language IN ('uz', 'ru', 'en')");
                    table.ForeignKey(
                        name: "fk_tg_groups_cook_bots_cook_bot_id_cook_id",
                        columns: x => new { x.cook_bot_id, x.cook_id },
                        principalTable: "cook_bots",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tg_groups_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "courier_links",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    courier_name = table.Column<string>(type: "text", nullable: true),
                    address_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    token = table.Column<string>(type: "text", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courier_links", x => x.id);
                    table.UniqueConstraint("ak_courier_links_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_courier_links_token_or_revoked", "(token IS NULL) = (revoked_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_courier_links_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "daily_menu_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    dish_id = table.Column<long>(type: "bigint", nullable: true),
                    price = table.Column<long>(type: "bigint", nullable: false),
                    portion_limit = table.Column<int>(type: "integer", nullable: true),
                    sold_count = table.Column<int>(type: "integer", nullable: false),
                    sold_out = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    listed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    set_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_menu_items", x => x.id);
                    table.UniqueConstraint("ak_daily_menu_items_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_daily_menu_items_dish_or_set", "(dish_id IS NULL) <> (set_id IS NULL)");
                    table.CheckConstraint("ck_daily_menu_items_portion_limit_positive", "portion_limit > 0");
                    table.CheckConstraint("ck_daily_menu_items_price_non_negative", "price >= 0");
                    table.CheckConstraint("ck_daily_menu_items_sold_count_within_limit", "sold_count >= 0 AND (portion_limit IS NULL OR sold_count <= portion_limit)");
                    table.ForeignKey(
                        name: "fk_daily_menu_items_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_daily_menu_items_dish_sets_set_id_cook_id",
                        columns: x => new { x.set_id, x.cook_id },
                        principalTable: "dish_sets",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_daily_menu_items_dishes_dish_id_cook_id",
                        columns: x => new { x.dish_id, x.cook_id },
                        principalTable: "dishes",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dish_set_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    set_id = table.Column<long>(type: "bigint", nullable: false),
                    dish_id = table.Column<long>(type: "bigint", nullable: false),
                    qty = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dish_set_items", x => x.id);
                    table.CheckConstraint("ck_dish_set_items_qty_range", "qty BETWEEN 1 AND 9");
                    table.ForeignKey(
                        name: "fk_dish_set_items_dish_sets_set_id_cook_id",
                        columns: x => new { x.set_id, x.cook_id },
                        principalTable: "dish_sets",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dish_set_items_dishes_dish_id_cook_id",
                        columns: x => new { x.dish_id, x.cook_id },
                        principalTable: "dishes",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_payment_orders",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    invoice_id = table.Column<long>(type: "bigint", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    external_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    wlcm_order_id = table.Column<long>(type: "bigint", nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    last_provider = table.Column<string>(type: "text", nullable: true),
                    provider = table.Column<string>(type: "text", nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_payment_orders", x => x.id);
                    table.CheckConstraint("ck_invoice_payment_orders_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_invoice_payment_orders_attempt_non_negative", "attempt >= 0");
                    table.CheckConstraint("ck_invoice_payment_orders_last_provider", "last_provider IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");
                    table.CheckConstraint("ck_invoice_payment_orders_provider", "provider IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");
                    table.CheckConstraint("ck_invoice_payment_orders_status", "status IN ('creating', 'open', 'paid', 'unapplied', 'cancelled', 'failed', 'unknown')");
                    table.ForeignKey(
                        name: "fk_invoice_payment_orders_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_payment_orders_invoices_invoice_id_cook_id",
                        columns: x => new { x.invoice_id, x.cook_id },
                        principalTable: "invoices",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "menu_posts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    message_id = table.Column<long>(type: "bigint", nullable: true),
                    last_edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    error = table.Column<string>(type: "text", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    has_photo = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    last_text = table.Column<string>(type: "text", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    edits_stopped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_shown_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_posts", x => x.id);
                    table.CheckConstraint("ck_menu_posts_posted_has_message", "(status = 'posted') = (message_id IS NOT NULL AND posted_at IS NOT NULL)");
                    table.CheckConstraint("ck_menu_posts_status", "status IN ('pending', 'posted', 'failed')");
                    table.ForeignKey(
                        name: "fk_menu_posts_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_menu_posts_tg_groups_group_id_cook_id",
                        columns: x => new { x.group_id, x.cook_id },
                        principalTable: "tg_groups",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    impersonating_cook_id = table.Column<long>(type: "bigint", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    entity = table.Column<string>(type: "text", nullable: true),
                    entity_id = table.Column<string>(type: "text", nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    actor_type = table.Column<string>(type: "text", nullable: false),
                    actor_user_id = table.Column<long>(type: "bigint", nullable: true),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    courier_link_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                    table.CheckConstraint("ck_audit_log_actor_type", "actor_type IN ('owner', 'support', 'cook', 'courier', 'system')");
                    table.CheckConstraint("ck_audit_log_actor_user", "(actor_type IN ('owner', 'support', 'cook')) = (actor_user_id IS NOT NULL)");
                    table.CheckConstraint("ck_audit_log_cook", "actor_type NOT IN ('cook', 'courier') OR cook_id IS NOT NULL");
                    table.CheckConstraint("ck_audit_log_courier_link", "(actor_type = 'courier') = (courier_link_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_audit_log_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_log_cooks_impersonating_cook_id",
                        column: x => x.impersonating_cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_log_courier_links_courier_link_id_cook_id",
                        columns: x => new { x.courier_link_id, x.cook_id },
                        principalTable: "courier_links",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_log_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "daily_menu_set_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_item_id = table.Column<long>(type: "bigint", nullable: false),
                    dish_id = table.Column<long>(type: "bigint", nullable: false),
                    qty = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_menu_set_items", x => x.id);
                    table.CheckConstraint("ck_daily_menu_set_items_qty_range", "qty BETWEEN 1 AND 9");
                    table.ForeignKey(
                        name: "fk_daily_menu_set_items_daily_menu_items_menu_item_id_cook_id",
                        columns: x => new { x.menu_item_id, x.cook_id },
                        principalTable: "daily_menu_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_daily_menu_set_items_dishes_dish_id_cook_id",
                        columns: x => new { x.dish_id, x.cook_id },
                        principalTable: "dishes",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "menu_item_bonuses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_item_id = table.Column<long>(type: "bigint", nullable: false),
                    bonus_item_id = table.Column<long>(type: "bigint", nullable: false),
                    position = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_item_bonuses", x => x.id);
                    table.CheckConstraint("ck_menu_item_bonuses_position_range", "position BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "fk_menu_item_bonuses_bonus_items_bonus_item_id_cook_id",
                        columns: x => new { x.bonus_item_id, x.cook_id },
                        principalTable: "bonus_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_menu_item_bonuses_daily_menu_items_menu_item_id_cook_id",
                        columns: x => new { x.menu_item_id, x.cook_id },
                        principalTable: "daily_menu_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "addresses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    address_text = table.Column<string>(type: "text", nullable: true),
                    lat = table.Column<double>(type: "double precision", nullable: true),
                    lng = table.Column<double>(type: "double precision", nullable: true),
                    contact_name = table.Column<string>(type: "text", nullable: true),
                    contact_phone = table.Column<string>(type: "text", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    kind = table.Column<string>(type: "text", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: true),
                    entrance = table.Column<string>(type: "text", nullable: true),
                    floor = table.Column<string>(type: "text", nullable: true),
                    apartment = table.Column<string>(type: "text", nullable: true),
                    landmark = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_addresses", x => x.id);
                    table.UniqueConstraint("ak_addresses_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_addresses_kind", "kind IN ('shared', 'personal')");
                    table.CheckConstraint("ck_addresses_kind_owner", "(kind = 'shared' AND cook_customer_id IS NULL) OR (kind = 'personal' AND cook_customer_id IS NOT NULL AND contact_name IS NULL AND contact_phone IS NULL)");
                    table.CheckConstraint("ck_addresses_point_or_text", "lat IS NOT NULL OR btrim(coalesce(address_text, '')) <> ''");
                    table.CheckConstraint("ck_addresses_point_pair", "(lat IS NULL) = (lng IS NULL)");
                    table.CheckConstraint("ck_addresses_point_range", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");
                    table.CheckConstraint("ck_addresses_shared_point", "kind = 'personal' OR lat IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_addresses_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_customers",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    default_address_id = table.Column<long>(type: "bigint", nullable: true),
                    reminders_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    can_message = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_customers", x => x.id);
                    table.UniqueConstraint("ak_cook_customers_id_cook_id", x => new { x.id, x.cook_id });
                    table.ForeignKey(
                        name: "fk_cook_customers_addresses_default_address_id_cook_id",
                        columns: x => new { x.default_address_id, x.cook_id },
                        principalTable: "addresses",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_customers_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_customers_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "group_addresses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    address_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_group_addresses_addresses_address_id_cook_id",
                        columns: x => new { x.address_id, x.cook_id },
                        principalTable: "addresses",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_group_addresses_tg_groups_group_id_cook_id",
                        columns: x => new { x.group_id, x.cook_id },
                        principalTable: "tg_groups",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    address_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    subtotal = table.Column<long>(type: "bigint", nullable: false),
                    delivery_fee = table.Column<long>(type: "bigint", nullable: false),
                    discount = table.Column<long>(type: "bigint", nullable: false),
                    total = table.Column<long>(type: "bigint", nullable: false),
                    payment_method = table.Column<string>(type: "text", nullable: false),
                    paid_status = table.Column<string>(type: "text", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    address_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    customer_pays_driver = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    delivery_km = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    fulfillment = table.Column<string>(type: "text", nullable: false, defaultValue: "delivery"),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                    table.UniqueConstraint("ak_orders_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_orders_delivery_fee_non_negative", "delivery_fee >= 0");
                    table.CheckConstraint("ck_orders_delivery_km_range", "delivery_km IS NULL OR delivery_km >= 0");
                    table.CheckConstraint("ck_orders_discount_non_negative", "discount >= 0");
                    table.CheckConstraint("ck_orders_driver_taxi_only", "NOT customer_pays_driver OR (fulfillment = 'taxi' AND delivery_fee = 0)");
                    table.CheckConstraint("ck_orders_fulfillment", "fulfillment IN ('delivery', 'taxi', 'pickup')");
                    table.CheckConstraint("ck_orders_paid_status", "paid_status IN ('unpaid', 'paid')");
                    table.CheckConstraint("ck_orders_payment_method", "payment_method IN ('cash', 'card')");
                    table.CheckConstraint("ck_orders_pickup_no_address", "(fulfillment = 'pickup') = (address_id IS NULL)");
                    table.CheckConstraint("ck_orders_pickup_no_fee", "fulfillment <> 'pickup' OR delivery_fee = 0");
                    table.CheckConstraint("ck_orders_ready_pickup_only", "ready_at IS NULL OR fulfillment = 'pickup'");
                    table.CheckConstraint("ck_orders_status", "status IN ('accepted', 'preparing', 'on_the_way', 'delivered', 'cancelled')");
                    table.CheckConstraint("ck_orders_subtotal_non_negative", "subtotal >= 0");
                    table.CheckConstraint("ck_orders_total_matches_parts", "total = subtotal + delivery_fee - discount");
                    table.CheckConstraint("ck_orders_total_non_negative", "total >= 0");
                    table.ForeignKey(
                        name: "fk_orders_addresses_address_id_cook_id",
                        columns: x => new { x.address_id, x.cook_id },
                        principalTable: "addresses",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_items",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_item_id = table.Column<long>(type: "bigint", nullable: false),
                    qty = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<long>(type: "bigint", nullable: false),
                    line_total = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_items", x => x.id);
                    table.UniqueConstraint("ak_order_items_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_order_items_line_total_matches", "line_total = qty * unit_price");
                    table.CheckConstraint("ck_order_items_qty_positive", "qty > 0");
                    table.CheckConstraint("ck_order_items_unit_price_non_negative", "unit_price >= 0");
                    table.ForeignKey(
                        name: "fk_order_items_daily_menu_items_menu_item_id_cook_id",
                        columns: x => new { x.menu_item_id, x.cook_id },
                        principalTable: "daily_menu_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_order_items_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    external_id = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    courier_link_id = table.Column<long>(type: "bigint", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.UniqueConstraint("ak_payments_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_payments_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_payments_method", "method IN ('cash', 'card', 'click', 'payme')");
                    table.CheckConstraint("ck_payments_pending_courier", "status <> 'pending' OR (courier_link_id IS NOT NULL AND order_id IS NOT NULL)");
                    table.CheckConstraint("ck_payments_status", "status IN ('confirmed', 'pending')");
                    table.ForeignKey(
                        name: "fk_payments_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_courier_links_courier_link_id_cook_id",
                        columns: x => new { x.courier_link_id, x.cook_id },
                        principalTable: "courier_links",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_item_bonuses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    order_item_id = table.Column<long>(type: "bigint", nullable: false),
                    bonus_item_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    position = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_item_bonuses", x => x.id);
                    table.CheckConstraint("ck_order_item_bonuses_name_length", "char_length(name) BETWEEN 1 AND 30");
                    table.ForeignKey(
                        name: "fk_order_item_bonuses_bonus_items_bonus_item_id_cook_id",
                        columns: x => new { x.bonus_item_id, x.cook_id },
                        principalTable: "bonus_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_order_item_bonuses_order_items_order_item_id_cook_id",
                        columns: x => new { x.order_item_id, x.cook_id },
                        principalTable: "order_items",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ledger_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_entries", x => x.id);
                    table.CheckConstraint("ck_ledger_entries_amount_sign", "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0) OR (type = 'adjustment' AND amount <> 0) OR (type = 'refund' AND amount < 0 AND order_id IS NOT NULL)");
                    table.CheckConstraint("ck_ledger_entries_type", "type IN ('order_charge', 'payment', 'adjustment', 'refund')");
                    table.ForeignKey(
                        name: "fk_ledger_entries_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_payments_payment_id_cook_id",
                        columns: x => new { x.payment_id, x.cook_id },
                        principalTable: "payments",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_entries_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_receipts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    amount_at_upload = table.Column<long>(type: "bigint", nullable: false),
                    confirmed_amount = table.Column<long>(type: "bigint", nullable: true),
                    card_last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    card_holder = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reject_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    object_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    key_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by = table.Column<long>(type: "bigint", nullable: false),
                    decided_by = table.Column<long>(type: "bigint", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_receipts", x => x.id);
                    table.CheckConstraint("ck_payment_receipts_amounts_non_negative", "amount_at_upload >= 0 AND (confirmed_amount IS NULL OR confirmed_amount >= 0)");
                    table.CheckConstraint("ck_payment_receipts_confirmed_amount", "(status = 'confirmed') = (confirmed_amount IS NOT NULL)");
                    table.CheckConstraint("ck_payment_receipts_size_positive", "size_bytes > 0");
                    table.CheckConstraint("ck_payment_receipts_status", "status IN ('pending', 'confirmed', 'rejected')");
                    table.ForeignKey(
                        name: "fk_payment_receipts_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_payments_payment_id_cook_id",
                        columns: x => new { x.payment_id, x.cook_id },
                        principalTable: "payments",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_users_decided_by",
                        column: x => x.decided_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_users_uploaded_by",
                        column: x => x.uploaded_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_addresses_cook_customer_id_cook_id",
                table: "addresses",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_addresses_cook_id_client_request_id",
                table: "addresses",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_admin_users_user_id",
                table: "admin_users",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_actor_user_id",
                table: "audit_log",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_cook_id",
                table: "audit_log",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_courier_link_id_cook_id",
                table: "audit_log",
                columns: new[] { "courier_link_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_created_at",
                table: "audit_log",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_impersonating_cook_id",
                table: "audit_log",
                column: "impersonating_cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bonus_items_cook_id",
                table: "bonus_items",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_creation_requests_cook_id",
                table: "bot_creation_requests",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_creation_requests_creator_telegram_id",
                table: "bot_creation_requests",
                column: "creator_telegram_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_errors_cook_id",
                table: "bot_errors",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_errors_created_at",
                table: "bot_errors",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_broadcasts_created_by",
                table: "broadcasts",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_bot_id_cook_id",
                table: "cook_bot_setup_steps",
                columns: new[] { "cook_bot_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_bot_id_kind",
                table: "cook_bot_setup_steps",
                columns: new[] { "cook_bot_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_id",
                table: "cook_bot_setup_steps",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_bot_id",
                table: "cook_bots",
                column: "bot_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots",
                column: "cook_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_cook_id_user_id",
                table: "cook_customers",
                columns: new[] { "cook_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_default_address_id_cook_id",
                table: "cook_customers",
                columns: new[] { "default_address_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_user_id",
                table: "cook_customers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_cook_registrations_user_id",
                table: "cook_registrations",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cooks_owner_user_id",
                table: "cooks",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_cooks_plan_id",
                table: "cooks",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_courier_links_menu_id_cook_id",
                table: "courier_links",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_courier_links_token",
                table: "courier_links",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_items_dish_id_cook_id",
                table: "daily_menu_items",
                columns: new[] { "dish_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_items_menu_id_cook_id",
                table: "daily_menu_items",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_items_menu_id_dish_id",
                table: "daily_menu_items",
                columns: new[] { "menu_id", "dish_id" },
                unique: true,
                filter: "dish_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_items_menu_id_set_id",
                table: "daily_menu_items",
                columns: new[] { "menu_id", "set_id" },
                unique: true,
                filter: "set_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_items_set_id_cook_id",
                table: "daily_menu_items",
                columns: new[] { "set_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_set_items_dish_id_cook_id",
                table: "daily_menu_set_items",
                columns: new[] { "dish_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_set_items_menu_item_id_cook_id",
                table: "daily_menu_set_items",
                columns: new[] { "menu_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_menu_set_items_menu_item_id_dish_id",
                table: "daily_menu_set_items",
                columns: new[] { "menu_item_id", "dish_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_daily_menus_cook_id_date",
                table: "daily_menus",
                columns: new[] { "cook_id", "date" },
                unique: true,
                filter: "status <> 'cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menus_status_deadline_at",
                table: "daily_menus",
                columns: new[] { "status", "deadline_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_terms_cook_id",
                table: "delivery_terms",
                column: "cook_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dish_set_items_dish_id_cook_id",
                table: "dish_set_items",
                columns: new[] { "dish_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_dish_set_items_set_id_cook_id",
                table: "dish_set_items",
                columns: new[] { "set_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_dish_set_items_set_id_dish_id",
                table: "dish_set_items",
                columns: new[] { "set_id", "dish_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dish_sets_cook_id",
                table: "dish_sets",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_dishes_cook_id",
                table: "dishes",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_events_cook_id_created_at",
                table: "events",
                columns: new[] { "cook_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_events_user_id",
                table: "events",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_addresses_address_id_cook_id",
                table: "group_addresses",
                columns: new[] { "address_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_addresses_group_id_address_id",
                table: "group_addresses",
                columns: new[] { "group_id", "address_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_group_addresses_group_id_cook_id",
                table: "group_addresses",
                columns: new[] { "group_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_link_tokens_cook_id",
                table: "group_link_tokens",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_link_tokens_token",
                table: "group_link_tokens",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_admin_user_id",
                table: "impersonation_sessions",
                column: "admin_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_code_hash",
                table: "impersonation_sessions",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_cook_id",
                table: "impersonation_sessions",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_invites_created_by",
                table: "invites",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_invites_token",
                table: "invites",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invites_used_by",
                table: "invites",
                column: "used_by");

            migrationBuilder.CreateIndex(
                name: "ux_invites_open_handover",
                table: "invites",
                column: "cook_id",
                unique: true,
                filter: "type = 'cook_handover' AND used_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_cook_id",
                table: "invoice_payment_orders",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_external_id",
                table: "invoice_payment_orders",
                column: "external_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_invoice_id_cook_id",
                table: "invoice_payment_orders",
                columns: new[] { "invoice_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_wlcm_order_id",
                table: "invoice_payment_orders",
                column: "wlcm_order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_invoice_payment_orders_live",
                table: "invoice_payment_orders",
                column: "invoice_id",
                unique: true,
                filter: "status IN ('creating', 'open')");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_cook_id_period_start",
                table: "invoices",
                columns: new[] { "cook_id", "period_start" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_due_at",
                table: "invoices",
                column: "due_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_plan_id",
                table: "invoices",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_cook_customer_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_cook_id",
                table: "ledger_entries",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_cook_money",
                table: "ledger_entries",
                columns: new[] { "cook_id", "created_at" },
                filter: "type IN ('payment', 'refund')");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_created_by",
                table: "ledger_entries",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_charge",
                table: "ledger_entries",
                column: "order_id",
                unique: true,
                filter: "type = 'order_charge'");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_payment_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "payment_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_payment_order",
                table: "ledger_entries",
                columns: new[] { "payment_id", "order_id" },
                unique: true,
                filter: "type = 'payment' AND order_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_location_requests_user_id_bot_id",
                table: "location_requests",
                columns: new[] { "user_id", "bot_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_menu_item_bonuses_bonus_item_id_cook_id",
                table: "menu_item_bonuses",
                columns: new[] { "bonus_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_item_bonuses_menu_item_id_bonus_item_id",
                table: "menu_item_bonuses",
                columns: new[] { "menu_item_id", "bonus_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_menu_item_bonuses_menu_item_id_cook_id",
                table: "menu_item_bonuses",
                columns: new[] { "menu_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_posts_group_id_cook_id",
                table: "menu_posts",
                columns: new[] { "group_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_posts_menu_id_cook_id",
                table: "menu_posts",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_posts_menu_id_group_id",
                table: "menu_posts",
                columns: new[] { "menu_id", "group_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_message_templates_cook_id",
                table: "message_templates",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_message_templates_key_lang_cook_id",
                table: "message_templates",
                columns: new[] { "key", "lang", "cook_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_order_item_bonuses_bonus_item_id_cook_id",
                table: "order_item_bonuses",
                columns: new[] { "bonus_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_order_item_bonuses_order_item_id_bonus_item_id",
                table: "order_item_bonuses",
                columns: new[] { "order_item_id", "bonus_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_order_item_bonuses_order_item_id_cook_id",
                table: "order_item_bonuses",
                columns: new[] { "order_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_order_items_menu_item_id_cook_id",
                table: "order_items",
                columns: new[] { "menu_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_order_items_order_id_cook_id",
                table: "order_items",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_address_id_cook_id",
                table: "orders",
                columns: new[] { "address_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_client_request_id",
                table: "orders",
                column: "client_request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_cook_customer_id_cook_id",
                table: "orders",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_cook_id_created_at",
                table: "orders",
                columns: new[] { "cook_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_created_by",
                table: "orders",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_orders_menu_id_cook_customer_id",
                table: "orders",
                columns: new[] { "menu_id", "cook_customer_id" },
                unique: true,
                filter: "status <> 'cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_orders_menu_id_cook_id",
                table: "orders",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_alert_key_chat_id",
                table: "outbox_messages",
                columns: new[] { "alert_key", "chat_id" },
                unique: true,
                filter: "alert_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_pending",
                table: "outbox_messages",
                column: "next_attempt_at",
                filter: "sent_at IS NULL AND failed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_cook_customer_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_cook_id_client_request_id",
                table: "payment_receipts",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_created_at",
                table: "payment_receipts",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_decided_by",
                table: "payment_receipts",
                column: "decided_by");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_object_key",
                table: "payment_receipts",
                column: "object_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_order_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_payment_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "payment_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_uploaded_by",
                table: "payment_receipts",
                column: "uploaded_by");

            migrationBuilder.CreateIndex(
                name: "ux_payment_receipts_live_order",
                table: "payment_receipts",
                column: "order_id",
                unique: true,
                filter: "status IN ('pending', 'confirmed')");

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_customer_id_cook_id",
                table: "payments",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_customer_id_created_at",
                table: "payments",
                columns: new[] { "cook_customer_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_id_client_request_id",
                table: "payments",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payments_courier_link_id_cook_id",
                table: "payments",
                columns: new[] { "courier_link_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_created_by",
                table: "payments",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_payments_order_id_cook_id",
                table: "payments",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ux_payments_pending_order",
                table: "payments",
                column: "order_id",
                unique: true,
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_phone_verification_requests_user_id_bot_id",
                table: "phone_verification_requests",
                columns: new[] { "user_id", "bot_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_receipt_deletions_next_attempt_at",
                table: "receipt_deletions",
                column: "next_attempt_at");

            migrationBuilder.CreateIndex(
                name: "ix_receipt_deletions_object_key",
                table: "receipt_deletions",
                column: "object_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_telegram_updates_created_at",
                table: "telegram_updates",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_tg_groups_cook_bot_id_chat_id",
                table: "tg_groups",
                columns: new[] { "cook_bot_id", "chat_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tg_groups_cook_bot_id_cook_id",
                table: "tg_groups",
                columns: new[] { "cook_bot_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tg_groups_cook_id",
                table: "tg_groups",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_phone",
                table: "users",
                column: "phone",
                filter: "telegram_user_id IS NULL AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_users_telegram_user_id",
                table: "users",
                column: "telegram_user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhook_checks_cook_id",
                table: "webhook_checks",
                column: "cook_id");

            migrationBuilder.AddForeignKey(
                name: "fk_addresses_cook_customers_cook_customer_id_cook_id",
                table: "addresses",
                columns: new[] { "cook_customer_id", "cook_id" },
                principalTable: "cook_customers",
                principalColumns: new[] { "id", "cook_id" },
                onDelete: ReferentialAction.Restrict);

            // ---- From here on: what EF does not generate from the model. ----

            // One name per plan and per cook's bonus, ignoring case: expression indexes.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ix_plans_name_lower ON plans (lower(name));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_bonus_items_cook_name ON bonus_items (cook_id, lower(name));");

            // The address bonuses of the first days: nothing has read them since the delivery terms replaced them
            // (2026-12-09), and a later migration drops them (SPEC "Yetkazish shartlari va olib ketish"). They are made
            // under their first names and then renamed, as production did it: the keys, indexes, sequences and NOT NULL
            // constraints of a renamed table keep the old name.
            migrationBuilder.CreateTable(
                name: "bonus_rules",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    address_id = table.Column<long>(type: "bigint", nullable: true),
                    type = table.Column<string>(type: "text", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<string>(type: "jsonb", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bonus_rules", x => x.id);
                    table.UniqueConstraint("ak_bonus_rules_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_bonus_rules_threshold_positive", "threshold > 0");
                    table.CheckConstraint("ck_bonus_rules_type", "type IN ('free_delivery', 'gift', 'discount')");
                    table.ForeignKey(
                        name: "fk_bonus_rules_addresses_address_id_cook_id",
                        columns: x => new { x.address_id, x.cook_id },
                        principalTable: "addresses",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_rules_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bonus_applications",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    rule_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    address_id = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bonus_applications", x => x.id);
                    table.CheckConstraint("ck_bonus_applications_amount_non_negative", "amount >= 0");
                    table.ForeignKey(
                        name: "fk_bonus_applications_addresses_address_id_cook_id",
                        columns: x => new { x.address_id, x.cook_id },
                        principalTable: "addresses",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_applications_bonus_rules_rule_id_cook_id",
                        columns: x => new { x.rule_id, x.cook_id },
                        principalTable: "bonus_rules",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_applications_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_applications_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_address_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "address_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_menu_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_order_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_rule_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "rule_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_rule_id_order_id",
                table: "bonus_applications",
                columns: new[] { "rule_id", "order_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bonus_rules_address_id_cook_id",
                table: "bonus_rules",
                columns: new[] { "address_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_rules_cook_id",
                table: "bonus_rules",
                column: "cook_id");

            migrationBuilder.Sql("ALTER TABLE bonus_applications RENAME TO legacy_bonus_applications;");
            migrationBuilder.Sql("ALTER TABLE bonus_rules RENAME TO legacy_bonus_rules;");

            // v_cook_daily_stats (SPEC "Metrikalar ta'riflari"): one row per cook and Asia/Tashkent day. An order counts on
            // its menu's date, whenever it was placed, so a menu and its pre-orders from the evening before land on the same
            // day. sum(bigint) is numeric in PostgreSQL; the cast keeps gmv in whole so'm as bigint.
            // A later migration that changes a column this view reads (orders.menu_id, cook_id, status, total,
            // cook_customer_id; daily_menus.id, cook_id, date, status) must drop the view and make it and its index again.
            migrationBuilder.Sql("""
                CREATE MATERIALIZED VIEW v_cook_daily_stats AS
                WITH menu_days AS (
                    SELECT cook_id, date
                    FROM daily_menus
                    WHERE status IN ('open', 'closed', 'delivered')
                    GROUP BY cook_id, date
                ), order_days AS (
                    SELECT o.cook_id,
                           m.date,
                           count(*) AS orders,
                           sum(o.total)::bigint AS gmv,
                           count(DISTINCT o.cook_customer_id) AS unique_customers
                    FROM orders o
                    JOIN daily_menus m ON m.id = o.menu_id AND m.cook_id = o.cook_id
                    WHERE o.status <> 'cancelled'
                    GROUP BY o.cook_id, m.date
                )
                SELECT coalesce(m.cook_id, o.cook_id) AS cook_id,
                       coalesce(m.date, o.date) AS date,
                       m.cook_id IS NOT NULL AS menu_published,
                       coalesce(o.orders, 0) AS orders,
                       coalesce(o.gmv, 0) AS gmv,
                       coalesce(o.unique_customers, 0) AS unique_customers
                FROM menu_days m
                FULL JOIN order_days o ON o.cook_id = m.cook_id AND o.date = m.date;
                """);

            // REFRESH MATERIALIZED VIEW CONCURRENTLY requires a unique index.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_v_cook_daily_stats_cook_id_date ON v_cook_daily_stats (cook_id, date);");

            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["id", "key", "lang", "text"],
                columnTypes: ["bigint", "text", "text", "text"],
                values: BaselineTemplates.Rows);
        }

        /// <summary>Refused: there is nothing before the first migration, so going back would drop every table.</summary>
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException(
                "The baseline is the first migration and is not rolled back: that would drop every table. To start over with a local "
                + "database, drop and recreate it (CLAUDE.md, \"Reset the local database\").");
    }
}
