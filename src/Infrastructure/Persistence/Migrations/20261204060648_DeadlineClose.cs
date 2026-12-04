using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 7 (CloseDeadlines): the cook's "each new order" choice, the once-per-menu reminder marks, the post's
    /// "Qabul yopildi" mark, the outbox's owner alert on a lost message, and unique indexes so a second close or a double
    /// "To'landi" can never charge, pay or apply a bonus twice.
    /// </summary>
    public partial class DeadlineClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "failure_alert",
                table: "outbox_messages",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_shown_at",
                table: "menu_posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cook_reminder_sent_at",
                table: "daily_menus",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "customer_reminder_sent_at",
                table: "daily_menus",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "notify_each_order",
                table: "cooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_charge",
                table: "ledger_entries",
                column: "order_id",
                unique: true,
                filter: "type = 'order_charge'");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_entries_order_payment",
                table: "ledger_entries",
                column: "order_id",
                unique: true,
                filter: "type = 'payment' AND order_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_bonus_applications_rule_id_order_id",
                table: "bonus_applications",
                columns: new[] { "rule_id", "order_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_ledger_entries_order_charge",
                table: "ledger_entries");

            migrationBuilder.DropIndex(
                name: "ix_ledger_entries_order_payment",
                table: "ledger_entries");

            migrationBuilder.DropIndex(
                name: "ix_bonus_applications_rule_id_order_id",
                table: "bonus_applications");

            migrationBuilder.DropColumn(
                name: "failure_alert",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "closed_shown_at",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "cook_reminder_sent_at",
                table: "daily_menus");

            migrationBuilder.DropColumn(
                name: "customer_reminder_sent_at",
                table: "daily_menus");

            migrationBuilder.DropColumn(
                name: "notify_each_order",
                table: "cooks");
        }
    }
}
