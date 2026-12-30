using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The carts of the cooks' public sites on their way to Telegram, what a site counts a day, and which orders began there
    /// (21-qadam, PR 3), with the bot's two texts. Backward compatible: the previous release leaves <c>orders.source</c> null.
    /// </summary>
    public partial class WebCarts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "orders",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cook_site_days",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    visits = table.Column<int>(type: "integer", nullable: false),
                    carts = table.Column<int>(type: "integer", nullable: false),
                    carts_opened = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_site_days", x => x.id);
                    table.CheckConstraint("ck_cook_site_days_non_negative", "visits >= 0 AND carts >= 0 AND carts_opened >= 0");
                    table.ForeignKey(
                        name: "fk_cook_site_days_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "web_carts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    menu_id = table.Column<long>(type: "bigint", nullable: false),
                    token = table.Column<string>(type: "text", nullable: false),
                    lines = table.Column<string>(type: "jsonb", nullable: false),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_web_carts", x => x.id);
                    table.ForeignKey(
                        name: "fk_web_carts_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_web_carts_daily_menus_menu_id_cook_id",
                        columns: x => new { x.menu_id, x.cook_id },
                        principalTable: "daily_menus",
                        principalColumns: ["id", "cook_id"],
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_source",
                table: "orders",
                sql: "source IN ('site')");

            migrationBuilder.CreateIndex(
                name: "ix_cook_site_days_cook_id_date",
                table: "cook_site_days",
                columns: ["cook_id", "date"],
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_web_carts_cook_id_client_request_id",
                table: "web_carts",
                columns: ["cook_id", "client_request_id"],
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_web_carts_expires_at",
                table: "web_carts",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_web_carts_menu_id_cook_id",
                table: "web_carts",
                columns: ["menu_id", "cook_id"]);

            migrationBuilder.CreateIndex(
                name: "ix_web_carts_token",
                table: "web_carts",
                column: "token",
                unique: true);

            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { "bot.web_cart", "uz", "{name}: savatingiz tayyor. Buyurtmani yakunlash uchun tugmani bosing." },
                    { "bot.web_cart", "ru", "{name}: ваша корзина готова. Нажмите кнопку, чтобы оформить заказ." },
                    { "bot.web_cart", "en", "{name}: your cart is ready. Tap the button to finish your order." },
                    { "bot.web_cart_button", "uz", "Savatni ochish" },
                    { "bot.web_cart_button", "ru", "Открыть корзину" },
                    { "bot.web_cart_button", "en", "Open the cart" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('bot.web_cart', 'bot.web_cart_button');");

            migrationBuilder.DropTable(
                name: "cook_site_days");

            migrationBuilder.DropTable(
                name: "web_carts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_source",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "source",
                table: "orders");
        }
    }
}
