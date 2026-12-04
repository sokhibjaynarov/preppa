using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Texts for refused menu posts told apart by Telegram's description (SPEC "Menyu posti", decision 16): a group that
    /// became a supergroup, and our own bugs ("technical", with an owner alert). Shared rows, Uzbek (Latin) and Russian.
    /// </summary>
    public partial class MenuPostFailureTexts : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Texts =
        [
            ["cook.menu_post_failed.upgraded",
                "Menyu posti \"{group}\" guruhiga chiqmadi: guruh supergroup'ga aylangan. Botni guruh havolasi orqali qaytadan qo'shing.",
                "Пост меню не вышел в группе \"{group}\": группа стала супергруппой. Добавьте бота заново по ссылке для группы."],
            ["cook.menu_post_failed.technical",
                "Menyu posti \"{group}\" guruhiga chiqmadi: texnik xato, tekshiryapmiz.",
                "Пост меню не вышел в группе \"{group}\": техническая ошибка, мы проверяем."],
            ["owner.menu_post_failed",
                "{cook}: menyu posti \"{group}\" guruhiga chiqmadi, so'rov xato: {error}",
                "{cook}: пост меню не вышел в группе \"{group}\", ошибка запроса: {error}"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { text[0], "uz", text[1] }, { text[0], "ru", text[2] } });
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }
        }
    }
}
