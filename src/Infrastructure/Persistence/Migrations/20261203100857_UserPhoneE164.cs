using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// users.phone holds E.164 only (ck_users_phone_e164), and a partial index finds the active phone customers
    /// with a given phone for the profile merge.
    /// </summary>
    public partial class UserPhoneE164 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_users_phone",
                table: "users",
                column: "phone",
                filter: "telegram_user_id IS NULL AND deleted_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_phone_e164",
                table: "users",
                sql: "phone ~ '^\\+[1-9][0-9]{7,14}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_phone",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_phone_e164",
                table: "users");
        }
    }
}
