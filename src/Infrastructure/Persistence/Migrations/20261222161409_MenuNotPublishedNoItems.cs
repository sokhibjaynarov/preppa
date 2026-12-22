using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cook's notice when a scheduled menu does not open because too little is left on it to sell (its dishes or sets
    /// were archived or taken off while it waited). No schema change.
    /// </summary>
    public partial class MenuNotPublishedNoItems : Migration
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
                    { "cook.menu_not_published_no_items", "uz", "{date} menyusi e'lon qilinmadi: unda sotish uchun taom yoki set yetarli emas (arxivlangan yoki o'chirilgan). Menyu qoralamaga qaytdi: uni to'ldirib, qayta e'lon qiling." },
                    { "cook.menu_not_published_no_items", "ru", "Меню на {date} не опубликовано: в нём не осталось нужных блюд или сетов (они в архиве или удалены). Меню вернулось в черновики: дополните его и опубликуйте снова." },
                    { "cook.menu_not_published_no_items", "en", "The menu for {date} was not published: it no longer has the dishes or sets it needs (archived or removed). The menu went back to drafts: add to it and publish again." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key = 'cook.menu_not_published_no_items';");
        }
    }
}
