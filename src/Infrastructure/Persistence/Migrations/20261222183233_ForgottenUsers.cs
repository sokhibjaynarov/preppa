using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A customer whose data was erased keeps a <c>users</c> row with neither a Telegram id nor a phone (<c>deleted_at</c>
    /// set). The previous release never writes such a row and reads one like any phone customer's.
    /// </summary>
    public partial class ForgottenUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users",
                sql: "telegram_user_id IS NOT NULL OR phone IS NOT NULL OR deleted_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users",
                sql: "telegram_user_id IS NOT NULL OR phone IS NOT NULL");
        }
    }
}
