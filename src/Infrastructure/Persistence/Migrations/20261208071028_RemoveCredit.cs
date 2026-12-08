using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Credit ("nasiya") is gone (owner, 2026-12-07): its settings, the credit limit, the weekly debt reminder and the
    /// statement (<c>debt_notices</c>) and their bot texts. An order paid "on credit" becomes cash (none expected: no cook had
    /// credit turned on). The ledger stays: it now tracks only what is not paid yet. The platform welcome no longer says
    /// "debts" (<see cref="TemplateTextChanges"/>: an owner's edit stays).
    /// </summary>
    public partial class RemoveCredit : Migration
    {
        /// <summary>The bot texts that went with credit: key, Uzbek (Latin), Russian (the standard text, for <c>Down</c>).</summary>
        internal static readonly string[][] RemovedTexts =
        [
            ["bot.debt.card", "\n\nTo'lov uchun: {card}", "\n\nДля оплаты: {card}"],
            ["bot.debt.more", "va yana {count} ta buyurtma", "и ещё заказов: {count}"],
            ["bot.debt.order_line", "{date} — {amount} so'm", "{date} — {amount} сум"],
            [
                "bot.debt_reminder",
                "{cook}: eslatma. Qarzingiz {amount} so'm.{card}\n\nBu eslatmani Mini App → Profil'da o'chirishingiz mumkin.",
                "{cook}: напоминание. Ваш долг {amount} сум.{card}\n\nОтключить это напоминание можно в Mini App → Профиль.",
            ],
            ["bot.debt_statement", "{cook}: hisob-kitob.\nJami qarz: {amount} so'm.\n{orders}{card}", "{cook}: расчёт.\nОбщий долг: {amount} сум.\n{orders}{card}"],
            [
                "cook.credit_limit_exceeded",
                "{name} nasiya limitidan oshdi: qarz {debt} so'm, limit {limit} so'm. Buyurtma qabul qilindi.",
                "{name} превысил лимит в долг: долг {debt} сум, лимит {limit} сум. Заказ принят.",
            ],
        ];
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE orders SET payment_method = 'cash' WHERE payment_method = 'credit';");
            foreach (var text in RemovedTexts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE key = '{text[0]}';");
            }

            TemplateTextChanges.Up(migrationBuilder, this);

            migrationBuilder.DropTable(
                name: "debt_notices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_payment_method",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cook_customers_credit_limit_non_negative",
                table: "cook_customers");

            migrationBuilder.DropColumn(
                name: "credit_alert_sent_at",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "credit_allowed",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "credit_block",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "debt_reminders_enabled",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "credit_limit",
                table: "cook_customers");

            migrationBuilder.DropColumn(
                name: "debt_reminders_enabled",
                table: "cook_customers");

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_payment_method",
                table: "orders",
                sql: "payment_method IN ('cash', 'card')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            TemplateTextChanges.Down(migrationBuilder, this);
            foreach (var text in RemovedTexts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }

            migrationBuilder.DropCheckConstraint(
                name: "ck_orders_payment_method",
                table: "orders");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "credit_alert_sent_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "credit_allowed",
                table: "cooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "credit_block",
                table: "cooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "debt_reminders_enabled",
                table: "cooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "credit_limit",
                table: "cook_customers",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "debt_reminders_enabled",
                table: "cook_customers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "debt_notices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    kind = table.Column<string>(type: "text", nullable: false),
                    notice_key = table.Column<string>(type: "text", nullable: false)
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

            migrationBuilder.AddCheckConstraint(
                name: "ck_orders_payment_method",
                table: "orders",
                sql: "payment_method IN ('cash', 'card', 'credit')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cook_customers_credit_limit_non_negative",
                table: "cook_customers",
                sql: "credit_limit >= 0");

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
        }
    }
}
