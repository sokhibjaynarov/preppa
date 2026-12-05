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
            // A broadcast of a removed admin has no author left to go back to; inventing one (0 matches no admin and breaks
            // the foreign key) or deleting the history would both be worse than refusing.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM broadcasts WHERE created_by IS NULL) THEN
                        RAISE EXCEPTION 'AdminRemoval cannot be rolled back: broadcasts by removed admins exist';
                    END IF;
                END $$;
                """);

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
