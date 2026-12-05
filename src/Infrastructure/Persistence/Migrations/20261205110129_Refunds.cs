using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 10, owner's decision (2026-12-05): there is no customer credit. What a cancelled or smaller order on a closed
    /// menu had paid over its total is given back: a new <c>refund</c> ledger type (negative, always on an order), and
    /// the bot line telling the customer the amount (uz, ru). Only widens the checks: existing rows fit.
    /// </summary>
    public partial class Refunds : Migration
    {
        private static readonly string[][] Texts =
        [
            ["bot.order_refunded",
                "\n{amount} so'm sizga qaytariladi.",
                "\n{amount} сум вам вернут."],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }

            migrationBuilder.DropCheckConstraint(
                name: "ck_ledger_entries_amount_sign",
                table: "ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ledger_entries_type",
                table: "ledger_entries");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ledger_entries_amount_sign",
                table: "ledger_entries",
                sql: "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0) OR (type = 'adjustment' AND amount <> 0) OR (type = 'refund' AND amount < 0 AND order_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ledger_entries_type",
                table: "ledger_entries",
                sql: "type IN ('order_charge', 'payment', 'adjustment', 'refund')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.DropCheckConstraint(
                name: "ck_ledger_entries_amount_sign",
                table: "ledger_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ledger_entries_type",
                table: "ledger_entries");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ledger_entries_amount_sign",
                table: "ledger_entries",
                sql: "(type = 'order_charge' AND amount < 0) OR (type = 'payment' AND amount > 0) OR (type = 'adjustment' AND amount <> 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ledger_entries_type",
                table: "ledger_entries",
                sql: "type IN ('order_charge', 'payment', 'adjustment')");
        }
    }
}
