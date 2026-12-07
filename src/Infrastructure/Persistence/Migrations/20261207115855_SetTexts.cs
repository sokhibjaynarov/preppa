using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot texts of step 17 (sets): the deadline summary's sold sets, kitchen total with its sources and a set's
    /// composition on the packing list; the group post's "Setlar" and "Alohida taomlar" headings and a set's composition
    /// line. Shared rows, Uzbek (Latin) and Russian. No schema change.
    /// </summary>
    public partial class SetTexts : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        internal static readonly string[][] Texts =
        [
            ["cook.summary.sets", "Sotilgan setlar:", "Продано сетов:"],
            ["cook.summary.kitchen_total", "Pishirish uchun jami:", "Всего приготовить:"],
            ["cook.summary.set_line", "tarkibi: {items}", "состав: {items}"],
            ["cook.summary.alone", "alohida: {qty}", "отдельно: {qty}"],
            ["menu_post.sets_header", "Setlar:", "Сеты:"],
            ["menu_post.dishes_header", "Alohida taomlar:", "Отдельные блюда:"],
            ["menu_post.set_items", "↳ {items}", "↳ {items}"],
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
