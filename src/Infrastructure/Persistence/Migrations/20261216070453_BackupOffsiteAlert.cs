using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The off-site copy of the backups (owner 2026-12-16): an owner alert when a backup was not uploaded to the R2
    /// backups bucket. No schema change.
    /// </summary>
    public partial class BackupOffsiteAlert : Migration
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
                    { "owner.backup_offsite_failed", "uz", "Zaxira R2'ga yuklanmadi: {problem}. Serverdagi nusxa bor; R2 token'i zaxira bucket'iga yoza olishini tekshiring." },
                    { "owner.backup_offsite_failed", "ru", "Резервная копия не загружена в R2: {problem}. Копия на сервере есть; проверьте, что токен R2 может писать в бакет резервных копий." },
                    { "owner.backup_offsite_failed", "en", "The backup was not uploaded to R2: {problem}. The copy on the server is there; check that the R2 token can write to the backups bucket." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key = 'owner.backup_offsite_failed';");
        }
    }
}
