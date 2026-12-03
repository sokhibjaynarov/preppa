using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MenuPerDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_daily_menus_cook_id",
                table: "daily_menus");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menus_cook_id_date",
                table: "daily_menus",
                columns: new[] { "cook_id", "date" },
                unique: true,
                filter: "status <> 'cancelled'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_daily_menus_cook_id_date",
                table: "daily_menus");

            migrationBuilder.CreateIndex(
                name: "ix_daily_menus_cook_id",
                table: "daily_menus",
                column: "cook_id");
        }
    }
}
