using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cook messages move to the cook's own bot (owner, 2026-12-07; SPEC "Telegram bot" → "Oshpazga xabarlar qaysi
    /// botdan"): <c>cook_bots.cook_chat_access</c> (false for every existing bot: the cook has to press Start there
    /// first), the daily hint's time, <c>outbox_messages.fallback_bot_id</c>, the new texts, and "Botingiz tayyor" asking
    /// the cook to open the bot first (<see cref="TemplateTextChanges"/>).
    /// </summary>
    public partial class CookChatAccess : Migration
    {
        private static readonly string[][] Texts =
        [
            [
                "bot.cook_welcome",
                "Salom, {name}! Bu sizning botingiz. Endi deadline xulosasi, buyurtmalar va eslatmalar shu yerga keladi.\n/today — bugungi holat\n/summary — xulosa",
                "Здравствуйте, {name}! Это ваш бот. Теперь итоги после дедлайна, заказы и напоминания будут приходить сюда.\n/today — состояние на сегодня\n/summary — итоги",
            ],
            ["bot.cook_panel_button", "Oshpaz paneli", "Панель повара"],
            [
                "cook.hint.start",
                "Xabarlar endi @{username} botingizdan keladi. Botni oching va Start bosing.",
                "Сообщения теперь приходят из вашего бота @{username}. Откройте бота и нажмите «Запустить» (Start).",
            ],
            [
                "cook.hint.broken",
                "Botingiz @{username} hozir ishlamayapti, shuning uchun xabar shu yerga keldi. Yordam: {support}",
                "Ваш бот @{username} сейчас не работает, поэтому сообщение пришло сюда. Помощь: {support}",
            ],
            ["cook.hint.button", "Botni ochish", "Открыть бота"],
            [
                "platform.today_moved",
                "Bu endi botingizda: @{username}. Uni oching va {command} yozing.",
                "Это теперь в вашем боте: @{username}. Откройте его и отправьте {command}.",
            ],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "fallback_bot_id",
                table: "outbox_messages",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "cook_chat_access",
                table: "cook_bots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cook_chat_access_at",
                table: "cook_bots",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cook_start_hint_at",
                table: "cook_bots",
                type: "timestamp with time zone",
                nullable: true);

            foreach (var text in Texts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }

            TemplateTextChanges.Up(migrationBuilder, this);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            TemplateTextChanges.Down(migrationBuilder, this);
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.DropColumn(
                name: "fallback_bot_id",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "cook_chat_access",
                table: "cook_bots");

            migrationBuilder.DropColumn(
                name: "cook_chat_access_at",
                table: "cook_bots");

            migrationBuilder.DropColumn(
                name: "cook_start_hint_at",
                table: "cook_bots");
        }
    }
}
