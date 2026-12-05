using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 13 (courier): a courier's cash is a pending payment for one order (<c>payments.order_id</c>, one pending per
    /// order, a pending one always names its link and order); the customer's "on the way" and "delivered" bot texts
    /// (uz, ru). Only adds: no pending payment exists before this step.
    /// </summary>
    public partial class CourierDelivery : Migration
    {
        private static readonly string[][] Texts =
        [
            ["bot.order_on_the_way",
                "{cook}: buyurtmangiz yo'lga chiqdi.",
                "{cook}: ваш заказ в пути."],
            ["bot.order_delivered",
                "{cook}: buyurtmangiz yetkazildi. Yoqimli ishtaha!",
                "{cook}: ваш заказ доставлен. Приятного аппетита!"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "order_id",
                table: "payments",
                type: "bigint",
                nullable: true);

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

            migrationBuilder.AddCheckConstraint(
                name: "ck_payments_pending_courier",
                table: "payments",
                sql: "status <> 'pending' OR (courier_link_id IS NOT NULL AND order_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_payments_orders_order_id_cook_id",
                table: "payments",
                columns: new[] { "order_id", "cook_id" },
                principalTable: "orders",
                principalColumns: new[] { "id", "cook_id" },
                onDelete: ReferentialAction.Restrict);

            foreach (var text in Texts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.DropForeignKey(
                name: "fk_payments_orders_order_id_cook_id",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_order_id_cook_id",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ux_payments_pending_order",
                table: "payments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payments_pending_courier",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "order_id",
                table: "payments");
        }
    }
}
