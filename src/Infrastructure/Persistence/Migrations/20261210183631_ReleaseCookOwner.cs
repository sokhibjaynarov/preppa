using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// "Egasini bo'shatish" (cook handover PR3): the texts for handing over a cook that already has a bot (its username
    /// and an "open the bot" button instead of "Botimni yaratish"), or whose trial stays from its earlier owner. No schema
    /// change: the release only writes existing columns.
    /// </summary>
    public partial class ReleaseCookOwner : Migration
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
                    { "owner.cook_handover_accepted_with_bot", "uz", "Oshpaz {cook} topshirib olindi: egasi {owner}. Bot: {bot}." },
                    { "owner.cook_handover_accepted_with_bot", "ru", "Повар {cook} передан: владелец {owner}. Бот: {bot}." },
                    { "owner.cook_handover_accepted_with_bot", "en", "The cook {cook} has been handed over: owner {owner}. Bot: {bot}." },
                    { "platform.handover_done_again", "uz", "Tabriklaymiz, {name}! {cook} endi sizniki. Endi botingizni yarating: tugmani bosing va Telegram'da tasdiqlang." },
                    { "platform.handover_done_again", "ru", "Поздравляем, {name}! {cook} теперь ваша кухня. Теперь создайте своего бота: нажмите кнопку и подтвердите в Telegram." },
                    { "platform.handover_done_again", "en", "Congratulations, {name}! {cook} is now yours. Now create your bot: tap the button and confirm in Telegram." },
                    { "platform.handover_done_with_bot", "uz", "Tabriklaymiz, {name}! {cook} endi sizniki. Uning boti — {bot}: buyurtmalar va xabarlarni olish uchun botni oching va Start bosing." },
                    { "platform.handover_done_with_bot", "ru", "Поздравляем, {name}! {cook} теперь ваша кухня. Её бот — {bot}: откройте его и нажмите Start, чтобы получать заказы и сообщения." },
                    { "platform.handover_done_with_bot", "en", "Congratulations, {name}! {cook} is now yours. Its bot is {bot}: open it and press Start to get orders and messages." },
                    { "platform.open_bot_button", "uz", "Botni ochish" },
                    { "platform.open_bot_button", "ru", "Открыть бота" },
                    { "platform.open_bot_button", "en", "Open the bot" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('owner.cook_handover_accepted_with_bot', 'platform.handover_done_again', 'platform.handover_done_with_bot', 'platform.open_bot_button');");
        }
    }
}
