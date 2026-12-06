using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The language picker of both bots (SPEC "Telegram bot" → "Til"; found on the test server): <c>/language</c> and its
    /// two buttons, the prompt and the confirmation (uz, ru), and the command's menu description. Only adds texts: the
    /// language itself is the existing <c>users.language</c>. The buttons are each language's own name, the same in both
    /// rows; the prompt is written in both languages, so a person who reads only one of them can still pick.
    /// Existing cook bots get <c>/language</c> in their menu from <c>BotLinksReconciler</c> (command list changed).
    /// </summary>
    public partial class BotLanguage : Migration
    {
        private const string Prompt = "Tilni tanlang / Выберите язык";
        private const string SavedUz = "Til: o'zbekcha. Endi xabarlar o'zbek tilida keladi.";
        private const string SavedRu = "Язык: русский. Теперь сообщения будут приходить на русском.";

        private static readonly string[][] Texts =
        [
            ["cmd.language", "Tilni o'zgartirish", "Сменить язык"],
            ["language.button_uz", "O'zbekcha", "O'zbekcha"],
            ["language.button_ru", "Русский", "Русский"],
            ["platform.language_prompt", Prompt, Prompt],
            ["platform.language_saved", SavedUz, SavedRu],
            ["bot.language_prompt", Prompt, Prompt],
            ["bot.language_saved", SavedUz, SavedRu],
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
