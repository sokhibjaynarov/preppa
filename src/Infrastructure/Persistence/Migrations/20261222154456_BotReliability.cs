using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bots' message queue and the statistics (audit 2026-12-22): a message may have a moment after which it is not
    /// sent (<c>outbox_messages.expires_at</c>), failed messages of the last day are counted for the monitoring page, the
    /// live orders of a menu get an index with everything <c>v_cook_daily_stats</c> adds up, and the owners get two new
    /// alerts. Backward compatible: the previous release ignores the new column.
    /// </summary>
    public partial class BotReliability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expires_at",
                table: "outbox_messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_failed_at",
                table: "outbox_messages",
                column: "failed_at",
                filter: "failed_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_orders_live_menu_totals",
                table: "orders",
                columns: ["menu_id", "cook_id"],
                filter: "status <> 'cancelled'")
                .Annotation("Npgsql:IndexInclude", new[] { "cook_customer_id", "total" });

            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { "owner.outbox_expired", "uz", "Telegram bot xabarlarini {hours} soatdan beri qabul qilmayapti, eskirganlari bekor qilindi (xato: {error}). Admin panel → Monitoring → Xabarlar navbati." },
                    { "owner.outbox_expired", "ru", "Telegram уже {hours} ч не принимает сообщения ботов, устаревшие отменены (ошибка: {error}). Админ-панель → Мониторинг → Очередь сообщений." },
                    { "owner.outbox_expired", "en", "Telegram has not accepted bot messages for {hours} hours; the old ones were dropped (error: {error}). Admin panel → Monitoring → Message queue." },
                    { "owner.webhook_moved", "uz", "{bot} webhook'i boshqa manzilga qaragan ekan, qayta o'rnatilyapti. Bu takrorlansa, bot tokeni boshqa joyda ham ishlatilyapti: tokenni yangilang." },
                    { "owner.webhook_moved", "ru", "Вебхук {bot} указывал на другой адрес, он устанавливается заново. Если это повторится, токен бота используется ещё где-то: обновите токен." },
                    { "owner.webhook_moved", "en", "The webhook of {bot} pointed to another address and is being set again. If this happens again, the bot's token is in use somewhere else: refresh the token." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('owner.outbox_expired', 'owner.webhook_moved');");

            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_failed_at",
                table: "outbox_messages");

            migrationBuilder.DropIndex(
                name: "ix_orders_live_menu_totals",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "expires_at",
                table: "outbox_messages");
        }
    }
}
