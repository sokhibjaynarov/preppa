using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 9: the start checklist's delivery-fee step is done by an explicit save (0 = free delivery counts), not by a fee
    /// above the default 0. A cook that already has a fee above 0 has plainly set it.
    /// </summary>
    public partial class DeliveryFeeSetAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "default_delivery_fee_set_at",
                table: "cooks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("UPDATE cooks SET default_delivery_fee_set_at = now() WHERE default_delivery_fee > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "default_delivery_fee_set_at",
                table: "cooks");
        }
    }
}
