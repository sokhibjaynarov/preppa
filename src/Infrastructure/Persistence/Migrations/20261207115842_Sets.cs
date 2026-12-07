using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Sets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_dishes_category",
                table: "dishes");

            migrationBuilder.AddColumn<string>(
                name: "sell_mode",
                table: "daily_menus",
                type: "text",
                nullable: false,
                defaultValue: "separate"); // existing menus sell dishes, as before step 17

            migrationBuilder.AlterColumn<long>(
                name: "dish_id",
                table: "daily_menu_items",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<bool>(
                name: "listed",
                table: "daily_menu_items",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<long>(
                name: "set_id",
                table: "daily_menu_items",
                type: "bigint",
                nullable: true);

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

            migrationBuilder.AddCheckConstraint(
                name: "ck_dishes_category",
                table: "dishes",
                sql: "category IN ('first_course', 'second_course', 'salad', 'drink', 'dessert', 'other')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_daily_menus_sell_mode",
                table: "daily_menus",
                sql: "sell_mode IN ('separate', 'sets', 'mixed')");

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

            migrationBuilder.AddCheckConstraint(
                name: "ck_daily_menu_items_dish_or_set",
                table: "daily_menu_items",
                sql: "(dish_id IS NULL) <> (set_id IS NULL)");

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

            migrationBuilder.AddForeignKey(
                name: "fk_daily_menu_items_dish_sets_set_id_cook_id",
                table: "daily_menu_items",
                columns: new[] { "set_id", "cook_id" },
                principalTable: "dish_sets",
                principalColumns: new[] { "id", "cook_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_daily_menu_items_dish_sets_set_id_cook_id",
                table: "daily_menu_items");

            migrationBuilder.DropTable(
                name: "daily_menu_set_items");

            migrationBuilder.DropTable(
                name: "dish_set_items");

            migrationBuilder.DropTable(
                name: "dish_sets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_dishes_category",
                table: "dishes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_daily_menus_sell_mode",
                table: "daily_menus");

            migrationBuilder.DropIndex(
                name: "ix_daily_menu_items_menu_id_dish_id",
                table: "daily_menu_items");

            migrationBuilder.DropIndex(
                name: "ix_daily_menu_items_menu_id_set_id",
                table: "daily_menu_items");

            migrationBuilder.DropIndex(
                name: "ix_daily_menu_items_set_id_cook_id",
                table: "daily_menu_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_daily_menu_items_dish_or_set",
                table: "daily_menu_items");

            migrationBuilder.DropColumn(
                name: "sell_mode",
                table: "daily_menus");

            migrationBuilder.DropColumn(
                name: "listed",
                table: "daily_menu_items");

            migrationBuilder.DropColumn(
                name: "set_id",
                table: "daily_menu_items");

            migrationBuilder.AlterColumn<long>(
                name: "dish_id",
                table: "daily_menu_items",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_dishes_category",
                table: "dishes",
                sql: "category IN ('first_course', 'second_course', 'salad', 'drink', 'dessert')");
        }
    }
}
