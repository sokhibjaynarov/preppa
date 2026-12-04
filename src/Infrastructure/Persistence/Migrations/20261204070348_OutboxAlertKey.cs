using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 7 review: an owner alert about a lost message names its event (<c>summary:&lt;menuId&gt;</c>), unique per
    /// chat, so a deadline summary whose every part fails still alerts each owner once.
    /// </summary>
    public partial class OutboxAlertKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "alert_key",
                table: "outbox_messages",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_alert_key_chat_id",
                table: "outbox_messages",
                columns: new[] { "alert_key", "chat_id" },
                unique: true,
                filter: "alert_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_alert_key_chat_id",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "alert_key",
                table: "outbox_messages");
        }
    }
}
