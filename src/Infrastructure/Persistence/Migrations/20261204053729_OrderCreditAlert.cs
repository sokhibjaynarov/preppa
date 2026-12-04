using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// orders.credit_alert_sent_at: the cook is told once per order that it took the customer over the credit limit
    /// (warn-only cooks), on placement or on a later change (step 6).
    /// </summary>
    public partial class OrderCreditAlert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "credit_alert_sent_at",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "credit_alert_sent_at",
                table: "orders");
        }
    }
}
