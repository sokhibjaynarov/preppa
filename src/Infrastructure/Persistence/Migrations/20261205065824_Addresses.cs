using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 9 (SPEC "Manzillar va xarita"): one concept, the address. Renames <c>offices</c> → <c>addresses</c>,
    /// <c>group_offices</c> → <c>group_addresses</c> and every <c>office_id</c> (<c>cook_customers</c> gets
    /// <c>default_address_id</c>), in place: no table is dropped, rows, ids and links stay. Shared addresses are the old
    /// offices; personal ones (a customer's) are new. <c>floor_note</c> moves into <c>note</c>. Every existing order gets
    /// its <c>address_snapshot</c>. Adds <c>cooks.default_delivery_fee</c> and <c>location_requests</c> (the bot fallback
    /// for the map), and rewrites the bot texts so no "ofis"/"офис" and no <c>{office}</c> placeholder is left.
    /// A single migration because production has no users yet (SPEC decision). A shared address must have a map point:
    /// an old row without one fails the migration (reset the local database, CLAUDE.md "Commands").
    /// </summary>
    public partial class Addresses : Migration
    {
        /// <summary>Shared texts rewritten without "ofis": key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Rewritten =
        [
            ["bot.description",
                "{name} — uy ovqatlari. Bugungi menyuni ko'ring va manzilingizga buyurtma bering.",
                "{name} — домашняя еда. Смотрите меню на сегодня и заказывайте с доставкой по вашему адресу."],
            ["bot.order_accepted",
                "Buyurtmangiz qabul qilindi: {items}. Jami: {total} so'm. Manzil: {address}. Deadline'gacha uni Mini App'da o'zgartirishingiz yoki bekor qilishingiz mumkin.",
                "Ваш заказ принят: {items}. Итого: {total} сум. Адрес: {address}. До дедлайна его можно изменить или отменить в Mini App."],
            ["platform.bot_ready",
                "Botingiz tayyor: @{username}. Uni mijozlaringiz guruhiga qo'shing: menyu shu guruhga chiqadi.",
                "Ваш бот готов: @{username}. Добавьте его в группу ваших клиентов: меню будет выходить в эту группу."],
            ["platform.welcome",
                "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu mijozlaringiz guruhiga chiqadi, buyurtmalar, bonus va qarzlar o'zi hisoblanadi.",
                "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу ваших клиентов, заказы, бонусы и долги считаются сами."],
        ];

        /// <summary>New texts: the "send your location through the bot" fallback and the delivery list. Key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Added =
        [
            ["bot.location_request",
                "Manzil uchun joylashuvingizni yuboring: pastdagi tugmani bosing.",
                "Отправьте своё местоположение для адреса: нажмите кнопку ниже."],
            ["bot.location_request.button", "Joylashuvni yuborish", "Отправить местоположение"],
            ["bot.location_received", "Joylashuv olindi.", "Местоположение получено."],
            ["bot.location_return",
                "Mini App'ga qayting va manzilni saqlang.",
                "Вернитесь в Mini App и сохраните адрес."],
            ["bot.location_return.button", "Mini App'ga qaytish", "Вернуться в Mini App"],

            // The delivery list: the new address fields, and the customer at a personal address.
            ["cook.summary.entrance", "{value}-kirish", "подъезд {value}"],
            ["cook.summary.floor", "{value}-qavat", "этаж {value}"],
            ["cook.summary.apartment", "{value}-xonadon", "кв. {value}"],
            ["cook.summary.landmark", "mo'ljal: {value}", "ориентир: {value}"],
            ["cook.summary.customer", "Mijoz: {contact}", "Клиент: {contact}"],

            // The owner's nightly report: personal addresses only counted.
            ["owner.report.personal", "shaxsiy {count}", "личные {count}"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tables, their constraints, indexes and sequences: renamed in place.
            migrationBuilder.RenameTable(name: "offices", newName: "addresses");
            migrationBuilder.RenameTable(name: "group_offices", newName: "group_addresses");
            migrationBuilder.Sql("""
                ALTER TABLE addresses RENAME CONSTRAINT pk_offices TO pk_addresses;
                ALTER TABLE addresses RENAME CONSTRAINT ak_offices_id_cook_id TO ak_addresses_id_cook_id;
                ALTER TABLE addresses RENAME CONSTRAINT ck_offices_delivery_fee_non_negative TO ck_addresses_delivery_fee_non_negative;
                ALTER TABLE addresses RENAME CONSTRAINT fk_offices_cooks_cook_id TO fk_addresses_cooks_cook_id;
                ALTER SEQUENCE offices_id_seq RENAME TO addresses_id_seq;
                ALTER TABLE group_addresses RENAME CONSTRAINT pk_group_offices TO pk_group_addresses;
                ALTER TABLE group_addresses RENAME CONSTRAINT fk_group_offices_offices_office_id_cook_id TO fk_group_addresses_addresses_address_id_cook_id;
                ALTER TABLE group_addresses RENAME CONSTRAINT fk_group_offices_tg_groups_group_id_cook_id TO fk_group_addresses_tg_groups_group_id_cook_id;
                ALTER SEQUENCE group_offices_id_seq RENAME TO group_addresses_id_seq;
                ALTER TABLE bonus_applications RENAME CONSTRAINT fk_bonus_applications_offices_office_id_cook_id TO fk_bonus_applications_addresses_address_id_cook_id;
                ALTER TABLE bonus_rules RENAME CONSTRAINT fk_bonus_rules_offices_office_id_cook_id TO fk_bonus_rules_addresses_address_id_cook_id;
                ALTER TABLE cook_customers RENAME CONSTRAINT fk_cook_customers_offices_office_id_cook_id TO fk_cook_customers_addresses_default_address_id_cook_id;
                ALTER TABLE orders RENAME CONSTRAINT fk_orders_offices_office_id_cook_id TO fk_orders_addresses_address_id_cook_id;
                DROP INDEX ix_offices_cook_id;
                """);

            migrationBuilder.RenameColumn(name: "office_id", table: "group_addresses", newName: "address_id");
            migrationBuilder.RenameIndex(name: "ix_group_offices_group_id_cook_id", table: "group_addresses", newName: "ix_group_addresses_group_id_cook_id");
            migrationBuilder.RenameIndex(name: "ix_group_offices_group_id_office_id", table: "group_addresses", newName: "ix_group_addresses_group_id_address_id");
            migrationBuilder.RenameIndex(name: "ix_group_offices_office_id_cook_id", table: "group_addresses", newName: "ix_group_addresses_address_id_cook_id");
            migrationBuilder.RenameColumn(name: "office_id", table: "orders", newName: "address_id");
            migrationBuilder.RenameIndex(name: "ix_orders_office_id_cook_id", table: "orders", newName: "ix_orders_address_id_cook_id");
            migrationBuilder.RenameColumn(name: "office_ids", table: "courier_links", newName: "address_ids");
            migrationBuilder.RenameColumn(name: "office_id", table: "cook_customers", newName: "default_address_id");
            migrationBuilder.RenameIndex(name: "ix_cook_customers_office_id_cook_id", table: "cook_customers", newName: "ix_cook_customers_default_address_id_cook_id");
            migrationBuilder.RenameColumn(name: "office_id", table: "bonus_rules", newName: "address_id");
            migrationBuilder.RenameIndex(name: "ix_bonus_rules_office_id_cook_id", table: "bonus_rules", newName: "ix_bonus_rules_address_id_cook_id");
            migrationBuilder.RenameColumn(name: "office_id", table: "bonus_applications", newName: "address_id");
            migrationBuilder.RenameIndex(name: "ix_bonus_applications_office_id_cook_id", table: "bonus_applications", newName: "ix_bonus_applications_address_id_cook_id");

            // PostgreSQL 18 names NOT NULL constraints after the table and column: keep those names in step too.
            migrationBuilder.Sql("""
                DO $$
                DECLARE row record;
                BEGIN
                    FOR row IN
                        SELECT conrelid::regclass AS tbl, conname
                        FROM pg_constraint
                        WHERE contype = 'n' AND conname LIKE '%office%'
                    LOOP
                        EXECUTE format('ALTER TABLE %s RENAME CONSTRAINT %I TO %I', row.tbl, row.conname,
                            replace(replace(row.conname, 'offices', 'addresses'), 'office', 'address'));
                    END LOOP;
                END $$;
                """);

            // The address fields (SPEC "Maydonlar").
            migrationBuilder.RenameColumn(name: "address", table: "addresses", newName: "address_text");
            migrationBuilder.AddColumn<string>(name: "kind", table: "addresses", type: "text", nullable: false, defaultValue: "shared");
            migrationBuilder.Sql("ALTER TABLE addresses ALTER COLUMN kind DROP DEFAULT;");
            migrationBuilder.AddColumn<long>(name: "cook_customer_id", table: "addresses", type: "bigint", nullable: true);
            migrationBuilder.AddColumn<string>(name: "entrance", table: "addresses", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "floor", table: "addresses", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "apartment", table: "addresses", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "landmark", table: "addresses", type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "note", table: "addresses", type: "text", nullable: true);
            migrationBuilder.AddColumn<Guid>(name: "client_request_id", table: "addresses", type: "uuid", nullable: true);
            migrationBuilder.Sql("UPDATE addresses SET note = floor_note WHERE floor_note IS NOT NULL;");
            migrationBuilder.DropColumn(name: "floor_note", table: "addresses");
            migrationBuilder.AlterColumn<long>(
                name: "delivery_fee", table: "addresses", type: "bigint", nullable: true, oldClrType: typeof(long), oldType: "bigint");

            migrationBuilder.AddCheckConstraint(name: "ck_addresses_kind", table: "addresses", sql: "kind IN ('shared', 'personal')");
            migrationBuilder.AddCheckConstraint(
                name: "ck_addresses_kind_owner",
                table: "addresses",
                sql: "(kind = 'shared' AND cook_customer_id IS NULL AND delivery_fee IS NOT NULL) OR (kind = 'personal' AND cook_customer_id IS NOT NULL AND delivery_fee IS NULL AND contact_name IS NULL AND contact_phone IS NULL)");
            migrationBuilder.AddCheckConstraint(name: "ck_addresses_point_pair", table: "addresses", sql: "(lat IS NULL) = (lng IS NULL)");
            migrationBuilder.AddCheckConstraint(name: "ck_addresses_point_range", table: "addresses", sql: "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");
            migrationBuilder.AddCheckConstraint(name: "ck_addresses_shared_point", table: "addresses", sql: "kind = 'personal' OR lat IS NOT NULL");
            migrationBuilder.AddCheckConstraint(name: "ck_addresses_point_or_text", table: "addresses", sql: "lat IS NOT NULL OR btrim(coalesce(address_text, '')) <> ''");

            migrationBuilder.CreateIndex(name: "ix_addresses_cook_customer_id_cook_id", table: "addresses", columns: ["cook_customer_id", "cook_id"]);
            migrationBuilder.CreateIndex(
                name: "ix_addresses_cook_id_client_request_id",
                table: "addresses",
                columns: ["cook_id", "client_request_id"],
                unique: true,
                filter: "client_request_id IS NOT NULL");
            migrationBuilder.AddForeignKey(
                name: "fk_addresses_cook_customers_cook_customer_id_cook_id",
                table: "addresses",
                columns: ["cook_customer_id", "cook_id"],
                principalTable: "cook_customers",
                principalColumns: ["id", "cook_id"],
                onDelete: ReferentialAction.Restrict);

            // Every existing order gets the copy of its address (keys as AddressSnapshot writes them).
            migrationBuilder.AddColumn<string>(name: "address_snapshot", table: "orders", type: "jsonb", nullable: true);
            migrationBuilder.Sql("""
                UPDATE orders o SET address_snapshot = jsonb_build_object(
                    'kind', a.kind, 'name', a.name, 'lat', a.lat, 'lng', a.lng, 'address_text', a.address_text,
                    'entrance', a.entrance, 'floor', a.floor, 'apartment', a.apartment, 'landmark', a.landmark, 'note', a.note,
                    'contact_name', a.contact_name, 'contact_phone', a.contact_phone)
                FROM addresses a
                WHERE a.id = o.address_id;
                """);
            migrationBuilder.Sql("ALTER TABLE orders ALTER COLUMN address_snapshot SET NOT NULL;");

            migrationBuilder.AddColumn<long>(name: "default_delivery_fee", table: "cooks", type: "bigint", nullable: false, defaultValue: 0L);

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
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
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
            migrationBuilder.CreateIndex(name: "ix_location_requests_user_id_bot_id", table: "location_requests", columns: ["user_id", "bot_id"], unique: true);

            // Bot texts: no "ofis"/"офис", no {office}. Placeholders change in every row (a cook's own copy too).
            migrationBuilder.Sql("""
                DELETE FROM message_templates WHERE key = 'cook.office_request';
                UPDATE message_templates SET key = 'cook.summary.stop' WHERE key = 'cook.summary.office';
                UPDATE message_templates
                SET text = replace(replace(text, '{offices}', '{addresses}'), '{office}', '{address}')
                WHERE text LIKE '%{office%';
                """);
            foreach (var text in Rewritten)
            {
                migrationBuilder.Sql(
                    $"UPDATE message_templates SET text = '{Escape(text[1])}' WHERE cook_id IS NULL AND key = '{text[0]}' AND lang = 'uz';");
                migrationBuilder.Sql(
                    $"UPDATE message_templates SET text = '{Escape(text[2])}' WHERE cook_id IS NULL AND key = '{text[0]}' AND lang = 'ru';");
            }

            foreach (var text in Added)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }
        }

        /// <summary>Back to offices, for a local database only (personal addresses and the new fields are lost).</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Added)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.Sql("""
                UPDATE message_templates SET key = 'cook.summary.office' WHERE key = 'cook.summary.stop';
                UPDATE message_templates
                SET text = replace(replace(text, '{addresses}', '{offices}'), '{address}', '{office}')
                WHERE key LIKE 'menu_post.bonus.%' OR key IN ('cook.summary.office', 'cook.new_order', 'cook.late_order', 'owner.report.cook', 'bot.order_accepted');
                """);
            migrationBuilder.DropTable(name: "location_requests");
            migrationBuilder.DropColumn(name: "default_delivery_fee", table: "cooks");
            migrationBuilder.DropColumn(name: "address_snapshot", table: "orders");

            migrationBuilder.Sql("""
                UPDATE cook_customers c SET default_address_id = NULL
                FROM addresses a WHERE a.id = c.default_address_id AND a.kind = 'personal';
                DELETE FROM addresses WHERE kind = 'personal';
                """);
            migrationBuilder.DropForeignKey(name: "fk_addresses_cook_customers_cook_customer_id_cook_id", table: "addresses");
            migrationBuilder.DropIndex(name: "ix_addresses_cook_id_client_request_id", table: "addresses");
            migrationBuilder.DropIndex(name: "ix_addresses_cook_customer_id_cook_id", table: "addresses");
            foreach (var check in new[] { "ck_addresses_kind", "ck_addresses_kind_owner", "ck_addresses_point_pair", "ck_addresses_point_range", "ck_addresses_shared_point", "ck_addresses_point_or_text" })
            {
                migrationBuilder.DropCheckConstraint(name: check, table: "addresses");
            }

            migrationBuilder.AddColumn<string>(name: "floor_note", table: "addresses", type: "text", nullable: true);
            migrationBuilder.Sql("UPDATE addresses SET floor_note = note;");
            migrationBuilder.Sql("UPDATE addresses SET delivery_fee = 0 WHERE delivery_fee IS NULL;");
            migrationBuilder.AlterColumn<long>(
                name: "delivery_fee", table: "addresses", type: "bigint", nullable: false, oldClrType: typeof(long), oldType: "bigint", oldNullable: true);
            foreach (var column in new[] { "kind", "cook_customer_id", "entrance", "floor", "apartment", "landmark", "note", "client_request_id" })
            {
                migrationBuilder.DropColumn(name: column, table: "addresses");
            }

            migrationBuilder.RenameColumn(name: "address_text", table: "addresses", newName: "address");
            migrationBuilder.CreateIndex(name: "ix_offices_cook_id", table: "addresses", column: "cook_id");

            migrationBuilder.RenameColumn(name: "address_id", table: "group_addresses", newName: "office_id");
            migrationBuilder.RenameIndex(name: "ix_group_addresses_group_id_cook_id", table: "group_addresses", newName: "ix_group_offices_group_id_cook_id");
            migrationBuilder.RenameIndex(name: "ix_group_addresses_group_id_address_id", table: "group_addresses", newName: "ix_group_offices_group_id_office_id");
            migrationBuilder.RenameIndex(name: "ix_group_addresses_address_id_cook_id", table: "group_addresses", newName: "ix_group_offices_office_id_cook_id");
            migrationBuilder.RenameColumn(name: "address_id", table: "orders", newName: "office_id");
            migrationBuilder.RenameIndex(name: "ix_orders_address_id_cook_id", table: "orders", newName: "ix_orders_office_id_cook_id");
            migrationBuilder.RenameColumn(name: "address_ids", table: "courier_links", newName: "office_ids");
            migrationBuilder.RenameColumn(name: "default_address_id", table: "cook_customers", newName: "office_id");
            migrationBuilder.RenameIndex(name: "ix_cook_customers_default_address_id_cook_id", table: "cook_customers", newName: "ix_cook_customers_office_id_cook_id");
            migrationBuilder.RenameColumn(name: "address_id", table: "bonus_rules", newName: "office_id");
            migrationBuilder.RenameIndex(name: "ix_bonus_rules_address_id_cook_id", table: "bonus_rules", newName: "ix_bonus_rules_office_id_cook_id");
            migrationBuilder.RenameColumn(name: "address_id", table: "bonus_applications", newName: "office_id");
            migrationBuilder.RenameIndex(name: "ix_bonus_applications_address_id_cook_id", table: "bonus_applications", newName: "ix_bonus_applications_office_id_cook_id");

            migrationBuilder.Sql("""
                ALTER TABLE addresses RENAME CONSTRAINT pk_addresses TO pk_offices;
                ALTER TABLE addresses RENAME CONSTRAINT ak_addresses_id_cook_id TO ak_offices_id_cook_id;
                ALTER TABLE addresses RENAME CONSTRAINT ck_addresses_delivery_fee_non_negative TO ck_offices_delivery_fee_non_negative;
                ALTER TABLE addresses RENAME CONSTRAINT fk_addresses_cooks_cook_id TO fk_offices_cooks_cook_id;
                ALTER SEQUENCE addresses_id_seq RENAME TO offices_id_seq;
                ALTER TABLE group_addresses RENAME CONSTRAINT pk_group_addresses TO pk_group_offices;
                ALTER TABLE group_addresses RENAME CONSTRAINT fk_group_addresses_addresses_address_id_cook_id TO fk_group_offices_offices_office_id_cook_id;
                ALTER TABLE group_addresses RENAME CONSTRAINT fk_group_addresses_tg_groups_group_id_cook_id TO fk_group_offices_tg_groups_group_id_cook_id;
                ALTER SEQUENCE group_addresses_id_seq RENAME TO group_offices_id_seq;
                ALTER TABLE bonus_applications RENAME CONSTRAINT fk_bonus_applications_addresses_address_id_cook_id TO fk_bonus_applications_offices_office_id_cook_id;
                ALTER TABLE bonus_rules RENAME CONSTRAINT fk_bonus_rules_addresses_address_id_cook_id TO fk_bonus_rules_offices_office_id_cook_id;
                ALTER TABLE cook_customers RENAME CONSTRAINT fk_cook_customers_addresses_default_address_id_cook_id TO fk_cook_customers_offices_office_id_cook_id;
                ALTER TABLE orders RENAME CONSTRAINT fk_orders_addresses_address_id_cook_id TO fk_orders_offices_office_id_cook_id;
                """);
            migrationBuilder.RenameTable(name: "group_addresses", newName: "group_offices");
            migrationBuilder.RenameTable(name: "addresses", newName: "offices");
        }

        private static string Escape(string text) => text.Replace("'", "''", StringComparison.Ordinal);
    }
}
