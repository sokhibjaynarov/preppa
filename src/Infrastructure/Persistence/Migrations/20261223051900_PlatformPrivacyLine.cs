using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The line with the link to the privacy policy that the platform bot adds where it asks a cook for a phone (only once
    /// <c>Telegram:PrivacyUrl</c> is set). No schema change.
    /// </summary>
    public partial class PlatformPrivacyLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { "platform.privacy_line", "uz", "Maxfiylik siyosati: {url}" },
                    { "platform.privacy_line", "ru", "Политика конфиденциальности: {url}" },
                    { "platform.privacy_line", "en", "Privacy policy: {url}" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key = 'platform.privacy_line';");
        }
    }
}
