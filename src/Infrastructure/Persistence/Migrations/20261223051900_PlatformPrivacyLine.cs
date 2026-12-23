using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lines with the links to the privacy policy and to the terms for cooks that the platform bot adds where it asks a
    /// cook for a phone (only once <c>Telegram:PrivacyUrl</c> is set). No schema change.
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
                    { "platform.documents", "uz", "Maxfiylik siyosati: {privacy}\nOshpazlar uchun shartlar: {terms}" },
                    { "platform.documents", "ru", "Политика конфиденциальности: {privacy}\nУсловия для поваров: {terms}" },
                    { "platform.documents", "en", "Privacy policy: {privacy}\nTerms for cooks: {terms}" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key = 'platform.documents';");
        }
    }
}
