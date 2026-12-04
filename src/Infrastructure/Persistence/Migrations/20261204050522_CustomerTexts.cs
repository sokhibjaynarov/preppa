using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot texts of the customer Mini App (step 6): the "order accepted" message the cook's bot sends the customer, and
    /// the platform bot's notes to the cook ("Mening ofisim yo'q" requests, a customer over the credit limit).
    /// Shared rows, Uzbek (Latin) and Russian.
    /// </summary>
    public partial class CustomerTexts : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Texts =
        [
            ["bot.order_accepted",
                "Buyurtmangiz qabul qilindi: {items}. Jami: {total} so'm. Ofis: {office}. Deadline'gacha uni Mini App'da o'zgartirishingiz yoki bekor qilishingiz mumkin.",
                "Ваш заказ принят: {items}. Итого: {total} сум. Офис: {office}. До дедлайна его можно изменить или отменить в Mini App."],
            ["cook.office_request",
                "Mijoz o'z ofisini ro'yxatdan topmadi: {name}, {phone}. Guruh: {group}. Izoh: {comment}. Ofisni qo'shing va guruhga biriktiring.",
                "Клиент не нашёл свой офис в списке: {name}, {phone}. Группа: {group}. Комментарий: {comment}. Добавьте офис и привяжите его к группе."],
            ["cook.credit_limit_exceeded",
                "{name} nasiya limitidan oshdi: qarz {debt} so'm, limit {limit} so'm. Buyurtma qabul qilindi.",
                "{name} превысил лимит в долг: долг {debt} сум, лимит {limit} сум. Заказ принят."],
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
