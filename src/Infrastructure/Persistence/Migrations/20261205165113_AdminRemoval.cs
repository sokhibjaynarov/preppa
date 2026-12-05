using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdminRemoval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_broadcasts_admin_users_created_by",
                table: "broadcasts");

            migrationBuilder.DropForeignKey(
                name: "fk_impersonation_sessions_admin_users_admin_user_id",
                table: "impersonation_sessions");

            migrationBuilder.AlterColumn<long>(
                name: "created_by",
                table: "broadcasts",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddForeignKey(
                name: "fk_broadcasts_admin_users_created_by",
                table: "broadcasts",
                column: "created_by",
                principalTable: "admin_users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_impersonation_sessions_admin_users_admin_user_id",
                table: "impersonation_sessions",
                column: "admin_user_id",
                principalTable: "admin_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_broadcasts_admin_users_created_by",
                table: "broadcasts");

            migrationBuilder.DropForeignKey(
                name: "fk_impersonation_sessions_admin_users_admin_user_id",
                table: "impersonation_sessions");

            migrationBuilder.AlterColumn<long>(
                name: "created_by",
                table: "broadcasts",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "fk_broadcasts_admin_users_created_by",
                table: "broadcasts",
                column: "created_by",
                principalTable: "admin_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_impersonation_sessions_admin_users_admin_user_id",
                table: "impersonation_sessions",
                column: "admin_user_id",
                principalTable: "admin_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
