using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cook bonuses (docs/superpowers/specs/2026-12-16-cook-bonus.md §4): the bonus catalog, the bonuses of a menu row and
    /// an order line's copy of them (names), plus the bot texts that list them. Existing data is unchanged.
    /// </summary>
    public partial class BonusItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_order_items_id_cook_id",
                table: "order_items",
                columns: new[] { "id", "cook_id" });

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
                        onDelete: ReferentialAction.Restrict);
                });

            // One name per cook ignoring case, archived ones included: an expression index (SQL), like plans.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_bonus_items_cook_name ON bonus_items (cook_id, lower(name));");

            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { "cook.order.bonuses", "uz", "Bonuslar: {bonuses}." },
                    { "cook.order.bonuses", "ru", "Бонусы: {bonuses}." },
                    { "cook.order.bonuses", "en", "Bonuses: {bonuses}." },
                    { "cook.summary.bonuses", "uz", "Bonuslar: {bonuses}" },
                    { "cook.summary.bonuses", "ru", "Бонусы: {bonuses}" },
                    { "cook.summary.bonuses", "en", "Bonuses: {bonuses}" },
                    { "menu_post.portion_bonus", "uz", "Har bir porsiyaga: {bonuses}" },
                    { "menu_post.portion_bonus", "ru", "К каждой порции: {bonuses}" },
                    { "menu_post.portion_bonus", "en", "With every portion: {bonuses}" },
                });

            migrationBuilder.CreateIndex(
                name: "ix_bonus_items_cook_id",
                table: "bonus_items",
                column: "cook_id");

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DELETE FROM message_templates WHERE key IN ('cook.order.bonuses', 'cook.summary.bonuses', 'menu_post.portion_bonus');");

            migrationBuilder.DropTable(
                name: "menu_item_bonuses");

            migrationBuilder.DropTable(
                name: "order_item_bonuses");

            migrationBuilder.DropTable(
                name: "bonus_items");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_order_items_id_cook_id",
                table: "order_items");
        }
    }
}
