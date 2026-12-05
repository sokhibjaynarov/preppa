using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ImpersonationSessionRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "admin_role",
                table: "impersonation_sessions",
                type: "text",
                nullable: false,
                defaultValue: "support");

            // Sessions that exist now started with their admin's current role.
            migrationBuilder.Sql("UPDATE impersonation_sessions s SET admin_role = a.role FROM admin_users a WHERE a.id = s.admin_user_id;");
            migrationBuilder.Sql("ALTER TABLE impersonation_sessions ALTER COLUMN admin_role DROP DEFAULT;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_impersonation_sessions_admin_role",
                table: "impersonation_sessions",
                sql: "admin_role IN ('owner', 'support')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_impersonation_sessions_admin_role",
                table: "impersonation_sessions");

            migrationBuilder.DropColumn(
                name: "admin_role",
                table: "impersonation_sessions");
        }
    }
}
