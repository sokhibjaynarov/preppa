using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 10 (debts): a payment by total amount may pay an order in parts, so the step 7 "one payment entry per order"
    /// index becomes one per (payment, order); payments get a client_request_id; cooks get the weekly debt reminder
    /// switch (off); <c>debt_notices</c> makes a reminder or statement go once; the new bot texts (uz, ru). Only adds:
    /// every existing payment entry has its own payment_id, so it fits the new index.
    /// </summary>
    public partial class DebtLedger : Migration
    {
        private static readonly string[][] Texts =
        [
            ["bot.debt_reminder",
                "{cook}: eslatma. Qarzingiz {amount} so'm.{card}",
                "{cook}: напоминание. Ваш долг {amount} сум.{card}"],
            ["bot.debt_statement",
                "{cook}: hisob-kitob.\nJami qarz: {amount} so'm.\n{orders}{card}",
                "{cook}: расчёт.\nОбщий долг: {amount} сум.\n{orders}{card}"],
            ["bot.debt.order_line", "{date} — {amount} so'm", "{date} — {amount} сум"],
            ["bot.debt.more", "va yana {count} ta buyurtma", "и ещё заказов: {count}"],
            ["bot.debt.card", "\n\nTo'lov uchun: {card}", "\n\nДля оплаты: {card}"],
            ["bot.order_edited_after_close",
                "{cook} {date} kungi buyurtmangizni o'zgartirdi: {items}. Summa: {old} so'm → {new} so'm.",
                "{cook} изменил(а) ваш заказ на {date}: {items}. Сумма: {old} сум → {new} сум."],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payments_cook_id",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_ledger_entries_order_payment",
                table: "ledger_entries");

            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "debt_reminders_enabled",
                table: "cooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "debt_notices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    notice_key = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debt_notices", x => x.id);
                    table.CheckConstraint("ck_debt_notices_kind", "kind IN ('weekly', 'statement')");
                    table.ForeignKey(
                        name: "fk_debt_notices_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_debt_notices_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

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
                name: "ix_ledger_entries_payment_order",
                table: "ledger_entries",
                columns: new[] { "payment_id", "order_id" },
                unique: true,
                filter: "type = 'payment' AND order_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_debt_notices_cook_customer_id_cook_id",
                table: "debt_notices",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_debt_notices_cook_customer_id_kind_notice_key",
                table: "debt_notices",
                columns: new[] { "cook_customer_id", "kind", "notice_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_debt_notices_cook_id",
                table: "debt_notices",
                column: "cook_id");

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

            migrationBuilder.DropTable(
                name: "debt_notices");

            migrationBuilder.DropIndex(
                name: "ix_payments_cook_customer_id_created_at",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_cook_id_client_request_id",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_ledger_entries_payment_order",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "debt_reminders_enabled",
                table: "cooks");

            migrationBuilder.CreateIndex(
                name: "ix_payments_cook_id",
                table: "payments",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_payment",
                table: "ledger_entries",
                column: "order_id",
                unique: true,
                filter: "type = 'payment' AND order_id IS NOT NULL");
        }
    }
}
