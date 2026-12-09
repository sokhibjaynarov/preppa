using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 19-qadam "Yetkazish shartlari va olib ketish". One <c>delivery_terms</c> row per cook, the same for every address,
    /// moved from <c>cooks.default_delivery_fee</c>: never saved → fixed with that fee, not configured (the start step
    /// stays open); saved as 0 → free; saved above 0 → fixed. Shared addresses lose their own fee (old orders keep theirs:
    /// amounts are frozen). The address bonus tables are renamed <c>legacy_*</c> and kept for one release (read by
    /// nothing); their bot texts go. Orders get pickup (no address, no fee), taxi and "ready". Down puts the columns back
    /// (shared addresses' old fees are not restored) and refuses while a pickup order exists.
    /// </summary>
    public partial class DeliveryTermsAndPickup : Migration
    {
        private static readonly string[] RemovedKeys =
        [
            "menu_post.bonus.discount", "menu_post.bonus.discount.reached", "menu_post.bonus.free_delivery",
            "menu_post.bonus.free_delivery.reached", "menu_post.bonus.gift", "menu_post.bonus.gift.reached", "cook.summary.gift",
        ];

        private static readonly (string Key, string Uz, string Ru, string En)[] NewTexts =
        [
            ("bot.order_ready_pickup",
                "{cook}: buyurtmangiz tayyor! Olib ketish manzili: {address}.{note}",
                "{cook}: ваш заказ готов! Адрес самовывоза: {address}.{note}",
                "{cook}: your order is ready! Pickup address: {address}.{note}"),
            ("bot.pickup_place", "olib ketish — {address}", "самовывоз — {address}", "pickup — {address}"),
            ("cook.order.pickup", "olib ketadi", "самовывоз", "pickup"),
            ("cook.order.taxi", "taksi", "такси", "taxi"),
            ("cook.summary.pickup_title", "Olib ketish:", "Самовывоз:", "Pickup:"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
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

            migrationBuilder.CreateIndex(
                name: "ix_delivery_terms_cook_id",
                table: "delivery_terms",
                column: "cook_id",
                unique: true);

            // Every cook gets their terms from the old fee to a personal address (SPEC §2).
            migrationBuilder.Sql("""
                INSERT INTO delivery_terms (cook_id, mode, fixed_fee, base_fee, per_km_fee, pickup_enabled, configured_at, updated_at)
                SELECT id,
                       CASE WHEN default_delivery_fee_set_at IS NOT NULL AND default_delivery_fee = 0 THEN 'free' ELSE 'fixed' END,
                       CASE WHEN default_delivery_fee_set_at IS NOT NULL AND default_delivery_fee = 0 THEN 0 ELSE default_delivery_fee END,
                       0, 0, false, default_delivery_fee_set_at, now()
                FROM cooks;
                """);

            // History for one release, read by nothing (the next release drops them).
            migrationBuilder.Sql("ALTER TABLE bonus_applications RENAME TO legacy_bonus_applications;");
            migrationBuilder.Sql("ALTER TABLE bonus_rules RENAME TO legacy_bonus_rules;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_addresses_delivery_fee_non_negative",
                table: "addresses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_addresses_kind_owner",
                table: "addresses");

            migrationBuilder.DropColumn(
                name: "default_delivery_fee",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "default_delivery_fee_set_at",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "delivery_fee",
                table: "addresses");

            migrationBuilder.AddCheckConstraint(
                name: "ck_addresses_kind_owner",
                table: "addresses",
                sql: "(kind = 'shared' AND cook_customer_id IS NULL) OR (kind = 'personal' AND cook_customer_id IS NOT NULL AND contact_name IS NULL AND contact_phone IS NULL)");

            migrationBuilder.AlterColumn<long>(
                name: "address_id",
                table: "orders",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<bool>(
                name: "customer_pays_driver",
                table: "orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "delivery_km",
                table: "orders",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            // Every existing order is a delivery (its fee, total and snapshot stay as they were).
            migrationBuilder.AddColumn<string>(
                name: "fulfillment",
                table: "orders",
                type: "text",
                nullable: false,
                defaultValue: "delivery");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ready_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_delivery_km_range",
                table: "orders",
                sql: "delivery_km IS NULL OR delivery_km >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_driver_taxi_only",
                table: "orders",
                sql: "NOT customer_pays_driver OR (fulfillment = 'taxi' AND delivery_fee = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_fulfillment",
                table: "orders",
                sql: "fulfillment IN ('delivery', 'taxi', 'pickup')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_pickup_no_address",
                table: "orders",
                sql: "(fulfillment = 'pickup') = (address_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_pickup_no_fee",
                table: "orders",
                sql: "fulfillment <> 'pickup' OR delivery_fee = 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_ready_pickup_only",
                table: "orders",
                sql: "ready_at IS NULL OR fulfillment = 'pickup'");

            // The bonus texts go everywhere (a cook's own copy too: nothing renders them any more).
            migrationBuilder.Sql($"DELETE FROM message_templates WHERE key IN ({string.Join(", ", Array.ConvertAll(RemovedKeys, key => $"'{key}'"))});");
            foreach (var (key, uz, ru, en) in NewTexts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { key, "uz", uz }, { key, "ru", ru }, { key, "en", en } });
            }

            TemplateTextChanges.Up(migrationBuilder, this);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A pickup order has no address: the old schema cannot hold it.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM orders WHERE fulfillment = 'pickup') THEN
                        RAISE EXCEPTION 'DeliveryTermsAndPickup Down: pickup orders exist and have no address';
                    END IF;
                END $$;
                """);

            TemplateTextChanges.Down(migrationBuilder, this);
            migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ({string.Join(", ", Array.ConvertAll(NewTexts, text => $"'{text.Key}'"))});");

            migrationBuilder.DropCheckConstraint(name: "ck_orders_delivery_km_range", table: "orders");
            migrationBuilder.DropCheckConstraint(name: "ck_orders_driver_taxi_only", table: "orders");
            migrationBuilder.DropCheckConstraint(name: "ck_orders_fulfillment", table: "orders");
            migrationBuilder.DropCheckConstraint(name: "ck_orders_pickup_no_address", table: "orders");
            migrationBuilder.DropCheckConstraint(name: "ck_orders_pickup_no_fee", table: "orders");
            migrationBuilder.DropCheckConstraint(name: "ck_orders_ready_pickup_only", table: "orders");
            migrationBuilder.DropColumn(name: "customer_pays_driver", table: "orders");
            migrationBuilder.DropColumn(name: "delivery_km", table: "orders");
            migrationBuilder.DropColumn(name: "fulfillment", table: "orders");
            migrationBuilder.DropColumn(name: "ready_at", table: "orders");
            migrationBuilder.AlterColumn<long>(
                name: "address_id",
                table: "orders",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddColumn<long>(name: "default_delivery_fee", table: "cooks", type: "bigint", nullable: false, defaultValue: 0L);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "default_delivery_fee_set_at", table: "cooks", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<long>(name: "delivery_fee", table: "addresses", type: "bigint", nullable: true);

            // The fixed fee goes back to the cook (other modes: 0); a shared address's old fee is gone (0).
            migrationBuilder.Sql("""
                UPDATE cooks c SET default_delivery_fee = CASE WHEN t.mode = 'fixed' THEN t.fixed_fee ELSE 0 END,
                                   default_delivery_fee_set_at = t.configured_at
                FROM delivery_terms t WHERE t.cook_id = c.id;
                UPDATE addresses SET delivery_fee = 0 WHERE kind = 'shared';
                """);

            migrationBuilder.DropCheckConstraint(name: "ck_addresses_kind_owner", table: "addresses");
            migrationBuilder.AddCheckConstraint(
                name: "ck_addresses_delivery_fee_non_negative",
                table: "addresses",
                sql: "delivery_fee >= 0");
            migrationBuilder.AddCheckConstraint(
                name: "ck_addresses_kind_owner",
                table: "addresses",
                sql: "(kind = 'shared' AND cook_customer_id IS NULL AND delivery_fee IS NOT NULL) OR (kind = 'personal' AND cook_customer_id IS NOT NULL AND delivery_fee IS NULL AND contact_name IS NULL AND contact_phone IS NULL)");

            migrationBuilder.Sql("ALTER TABLE legacy_bonus_rules RENAME TO bonus_rules;");
            migrationBuilder.Sql("ALTER TABLE legacy_bonus_applications RENAME TO bonus_applications;");
            migrationBuilder.DropTable(name: "delivery_terms");
        }
    }
}
