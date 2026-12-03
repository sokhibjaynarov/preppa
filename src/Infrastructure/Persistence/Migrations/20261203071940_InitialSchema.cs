using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
                    table.CheckConstraint("ck_plans_per_order_price_non_negative", "per_order_price >= 0");
                    table.CheckConstraint("ck_plans_trial_days_non_negative", "trial_days >= 0");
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
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    telegram_user_id = table.Column<long>(type: "bigint", nullable: false),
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
                    table.CheckConstraint("ck_users_language", "language IN ('uz', 'ru')");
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
                name: "cooks",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    owner_user_id = table.Column<long>(type: "bigint", nullable: false),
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
                    credit_allowed = table.Column<bool>(type: "boolean", nullable: false),
                    credit_block = table.Column<bool>(type: "boolean", nullable: false),
                    last_active_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invites", x => x.id);
                    table.CheckConstraint("ck_invites_type", "type IN ('cook', 'admin')");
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
                name: "broadcasts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    text = table.Column<string>(type: "text", nullable: false),
                    audience = table.Column<string>(type: "jsonb", nullable: false),
                    sent_count = table.Column<int>(type: "integer", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_broadcasts", x => x.id);
                    table.CheckConstraint("ck_broadcasts_failed_count_non_negative", "failed_count >= 0");
                    table.CheckConstraint("ck_broadcasts_sent_count_non_negative", "sent_count >= 0");
                    table.ForeignKey(
                        name: "fk_broadcasts_admin_users_created_by",
                        column: x => x.created_by,
                        principalTable: "admin_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    admin_user_id = table.Column<long>(type: "bigint", nullable: false),
                    impersonating_cook_id = table.Column<long>(type: "bigint", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    entity = table.Column<string>(type: "text", nullable: true),
                    entity_id = table.Column<string>(type: "text", nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                    table.ForeignKey(
                        name: "fk_audit_log_admin_users_admin_user_id",
                        column: x => x.admin_user_id,
                        principalTable: "admin_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_log_cooks_impersonating_cook_id",
                        column: x => x.impersonating_cook_id,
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_menus", x => x.id);
                    table.UniqueConstraint("ak_daily_menus_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_daily_menus_status", "status IN ('draft', 'scheduled', 'open', 'closed', 'delivered', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_daily_menus_cooks_cook_id",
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
                    table.CheckConstraint("ck_dishes_category", "category IN ('first_course', 'second_course', 'salad', 'drink', 'dessert')");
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
                    table.CheckConstraint("ck_events_type", "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked')");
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoices", x => x.id);
                    table.CheckConstraint("ck_invoices_amount_non_negative", "amount >= 0");
                    table.CheckConstraint("ck_invoices_method", "method IN ('cash', 'card', 'click', 'payme')");
                    table.CheckConstraint("ck_invoices_period_order", "period_end > period_start");
                    table.CheckConstraint("ck_invoices_status", "status IN ('pending', 'paid', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_invoices_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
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
                    table.CheckConstraint("ck_message_templates_lang", "lang IN ('uz', 'ru')");
                    table.ForeignKey(
                        name: "fk_message_templates_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    address = table.Column<string>(type: "text", nullable: true),
                    lat = table.Column<double>(type: "double precision", nullable: true),
                    lng = table.Column<double>(type: "double precision", nullable: true),
                    floor_note = table.Column<string>(type: "text", nullable: true),
                    contact_name = table.Column<string>(type: "text", nullable: true),
                    contact_phone = table.Column<string>(type: "text", nullable: true),
                    delivery_fee = table.Column<long>(type: "bigint", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_offices", x => x.id);
                    table.UniqueConstraint("ak_offices_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_offices_delivery_fee_non_negative", "delivery_fee >= 0");
                    table.ForeignKey(
                        name: "fk_offices_cooks_cook_id",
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tg_groups", x => x.id);
                    table.UniqueConstraint("ak_tg_groups_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_tg_groups_bot_status", "bot_status IN ('member', 'administrator', 'restricted', 'left', 'kicked')");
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
                    office_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    token = table.Column<string>(type: "text", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courier_links", x => x.id);
                    table.UniqueConstraint("ak_courier_links_id_cook_id", x => new { x.id, x.cook_id });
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
                    dish_id = table.Column<long>(type: "bigint", nullable: false),
                    price = table.Column<long>(type: "bigint", nullable: false),
                    portion_limit = table.Column<int>(type: "integer", nullable: true),
                    sold_count = table.Column<int>(type: "integer", nullable: false),
                    sold_out = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_menu_items", x => x.id);
                    table.UniqueConstraint("ak_daily_menu_items_id_cook_id", x => new { x.id, x.cook_id });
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
                        name: "fk_daily_menu_items_dishes_dish_id_cook_id",
                        columns: x => new { x.dish_id, x.cook_id },
                        principalTable: "dishes",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bonus_rules",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    office_id = table.Column<long>(type: "bigint", nullable: true),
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
                        name: "fk_bonus_rules_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_rules_offices_office_id_cook_id",
                        columns: x => new { x.office_id, x.cook_id },
                        principalTable: "offices",
                        principalColumns: new[] { "id", "cook_id" },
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
                    office_id = table.Column<long>(type: "bigint", nullable: true),
                    credit_limit = table.Column<long>(type: "bigint", nullable: true),
                    reminders_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    can_message = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_customers", x => x.id);
                    table.UniqueConstraint("ak_cook_customers_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_cook_customers_credit_limit_non_negative", "credit_limit >= 0");
                    table.ForeignKey(
                        name: "fk_cook_customers_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_customers_offices_office_id_cook_id",
                        columns: x => new { x.office_id, x.cook_id },
                        principalTable: "offices",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_customers_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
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
                    message_id = table.Column<long>(type: "bigint", nullable: false),
                    last_edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_posts", x => x.id);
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
                name: "orders",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    office_id = table.Column<long>(type: "bigint", nullable: false),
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                    table.UniqueConstraint("ak_orders_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_orders_delivery_fee_non_negative", "delivery_fee >= 0");
                    table.CheckConstraint("ck_orders_discount_non_negative", "discount >= 0");
                    table.CheckConstraint("ck_orders_paid_status", "paid_status IN ('unpaid', 'paid')");
                    table.CheckConstraint("ck_orders_payment_method", "payment_method IN ('cash', 'card', 'credit')");
                    table.CheckConstraint("ck_orders_status", "status IN ('accepted', 'preparing', 'on_the_way', 'delivered', 'cancelled')");
                    table.CheckConstraint("ck_orders_subtotal_non_negative", "subtotal >= 0");
                    table.CheckConstraint("ck_orders_total_matches_parts", "total = subtotal + delivery_fee - discount");
                    table.CheckConstraint("ck_orders_total_non_negative", "total >= 0");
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
                        name: "fk_orders_offices_office_id_cook_id",
                        columns: x => new { x.office_id, x.cook_id },
                        principalTable: "offices",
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.UniqueConstraint("ak_payments_id_cook_id", x => new { x.id, x.cook_id });
                    table.CheckConstraint("ck_payments_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_payments_method", "method IN ('cash', 'card', 'click', 'payme')");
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
                        name: "fk_payments_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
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
                    office_id = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bonus_applications", x => x.id);
                    table.CheckConstraint("ck_bonus_applications_amount_non_negative", "amount >= 0");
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
                        name: "fk_bonus_applications_offices_office_id_cook_id",
                        columns: x => new { x.office_id, x.cook_id },
                        principalTable: "offices",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bonus_applications_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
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
                    table.CheckConstraint("ck_ledger_entries_amount_sign", "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0) OR (type = 'adjustment' AND amount <> 0)");
                    table.CheckConstraint("ck_ledger_entries_type", "type IN ('order_charge', 'payment', 'adjustment')");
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

            migrationBuilder.CreateIndex(
                name: "ix_admin_users_user_id",
                table: "admin_users",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_admin_user_id",
                table: "audit_log",
                column: "admin_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_impersonating_cook_id",
                table: "audit_log",
                column: "impersonating_cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_menu_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "menu_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_office_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "office_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_order_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_rule_id_cook_id",
                table: "bonus_applications",
                columns: new[] { "rule_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_rules_cook_id",
                table: "bonus_rules",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bonus_rules_office_id_cook_id",
                table: "bonus_rules",
                columns: new[] { "office_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bot_errors_cook_id",
                table: "bot_errors",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_broadcasts_created_by",
                table: "broadcasts",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_bot_id",
                table: "cook_bots",
                column: "bot_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_cook_id_user_id",
                table: "cook_customers",
                columns: new[] { "cook_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_office_id_cook_id",
                table: "cook_customers",
                columns: new[] { "office_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cook_customers_user_id",
                table: "cook_customers",
                column: "user_id");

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
                name: "ix_daily_menus_cook_id",
                table: "daily_menus",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menus_status_deadline_at",
                table: "daily_menus",
                columns: new[] { "status", "deadline_at" });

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
                name: "ix_invoices_cook_id_period_start",
                table: "invoices",
                columns: new[] { "cook_id", "period_start" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_cook_customer_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_cook_id",
                table: "ledger_entries",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_created_by",
                table: "ledger_entries",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_payment_id_cook_id",
                table: "ledger_entries",
                columns: new[] { "payment_id", "cook_id" });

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
                name: "ix_offices_cook_id",
                table: "offices",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_items_menu_item_id_cook_id",
                table: "order_items",
                columns: new[] { "menu_item_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_order_items_order_id_cook_id",
                table: "order_items",
                columns: new[] { "order_id", "cook_id" });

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
                name: "ix_orders_office_id_cook_id",
                table: "orders",
                columns: new[] { "office_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_customer_id_cook_id",
                table: "payments",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_id",
                table: "payments",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_courier_link_id_cook_id",
                table: "payments",
                columns: new[] { "courier_link_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payments_created_by",
                table: "payments",
                column: "created_by");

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
                name: "ix_users_telegram_user_id",
                table: "users",
                column: "telegram_user_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log");

            migrationBuilder.DropTable(
                name: "bonus_applications");

            migrationBuilder.DropTable(
                name: "bot_errors");

            migrationBuilder.DropTable(
                name: "broadcasts");

            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "invites");

            migrationBuilder.DropTable(
                name: "invoices");

            migrationBuilder.DropTable(
                name: "ledger_entries");

            migrationBuilder.DropTable(
                name: "menu_posts");

            migrationBuilder.DropTable(
                name: "message_templates");

            migrationBuilder.DropTable(
                name: "order_items");

            migrationBuilder.DropTable(
                name: "settings");

            migrationBuilder.DropTable(
                name: "bonus_rules");

            migrationBuilder.DropTable(
                name: "admin_users");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "tg_groups");

            migrationBuilder.DropTable(
                name: "daily_menu_items");

            migrationBuilder.DropTable(
                name: "orders");

            migrationBuilder.DropTable(
                name: "courier_links");

            migrationBuilder.DropTable(
                name: "cook_bots");

            migrationBuilder.DropTable(
                name: "dishes");

            migrationBuilder.DropTable(
                name: "cook_customers");

            migrationBuilder.DropTable(
                name: "daily_menus");

            migrationBuilder.DropTable(
                name: "offices");

            migrationBuilder.DropTable(
                name: "cooks");

            migrationBuilder.DropTable(
                name: "plans");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
