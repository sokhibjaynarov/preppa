using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Production deploy: owner alerts of the server itself — the nightly backup failed or was not copied to the second
    /// location, the newest backup is too old, the server's RAM or disk is above its limit. No schema change.
    /// </summary>
    public partial class ServerAlerts : Migration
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
                    { "owner.backup_failed", "uz", "Kechki zaxira ({date}) olinmadi: {problem}. Admin panel → Monitoring → nightly-backup." },
                    { "owner.backup_failed", "ru", "Ночная резервная копия ({date}) не создана: {problem}. Админ-панель → Мониторинг → nightly-backup." },
                    { "owner.backup_failed", "en", "The nightly backup ({date}) was not made: {problem}. Admin panel → Monitoring → nightly-backup." },
                    { "owner.backup_mirror_failed", "uz", "Zaxira ikkinchi joyga ko'chirilmadi: {problem}. Serverdagi nusxa bor; Tailscale va SSH kalitini tekshiring." },
                    { "owner.backup_mirror_failed", "ru", "Резервная копия не скопирована во второе место: {problem}. Копия на сервере есть; проверьте Tailscale и SSH-ключ." },
                    { "owner.backup_mirror_failed", "en", "The backup was not copied to the second location: {problem}. The copy on the server is there; check Tailscale and the SSH key." },
                    { "owner.backup_stale", "uz", "Oxirgi zaxira {hours} soat oldin olingan: kechki zaxira ishlamayapti. Admin panel → Monitoring → nightly-backup." },
                    { "owner.backup_stale", "ru", "Последняя резервная копия создана {hours} ч назад: ночное копирование не работает. Админ-панель → Мониторинг → nightly-backup." },
                    { "owner.backup_stale", "en", "The last backup was made {hours} hours ago: the nightly backup is not running. Admin panel → Monitoring → nightly-backup." },
                    { "owner.disk_high", "uz", "Server diski {percent}% band (chegara {limit}%). Eski image'lar va zaxiralarni tekshiring." },
                    { "owner.disk_high", "ru", "Диск сервера занят на {percent}% (порог {limit}%). Проверьте старые образы и резервные копии." },
                    { "owner.disk_high", "en", "The server disk is {percent}% full (limit {limit}%). Check old images and backups." },
                    { "owner.memory_high", "uz", "Server RAM'i {percent}% band (chegara {limit}%). Konteynerlar xotirasini tekshiring." },
                    { "owner.memory_high", "ru", "Оперативная память сервера занята на {percent}% (порог {limit}%). Проверьте память контейнеров." },
                    { "owner.memory_high", "en", "The server's RAM is {percent}% used (limit {limit}%). Check the containers' memory." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('owner.backup_failed', 'owner.backup_mirror_failed', 'owner.backup_stale', 'owner.disk_high', 'owner.memory_high');");
        }
    }
}
