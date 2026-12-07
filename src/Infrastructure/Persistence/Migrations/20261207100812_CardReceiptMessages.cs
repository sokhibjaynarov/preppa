using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 16 (card receipts): the analytics event types <c>receipt_uploaded</c>, <c>receipt_confirmed</c>,
    /// <c>receipt_rejected</c>, and the messages (uz, ru): the cook hears of a new receipt from the platform bot, the
    /// customer of the decision from the cook's bot (the reason is the cook's plain text). Only widens the check.
    /// </summary>
    public partial class CardReceiptMessages : Migration
    {
        private static readonly string[][] Texts =
        [
            ["cook.receipt_uploaded",
                "{name}: #{order} buyurtma uchun to'lov cheki keldi: {amount} so'm. Mini App → Buyurtmalar.",
                "{name}: пришёл чек оплаты за заказ #{order}: {amount} сум. Mini App → Заказы."],
            ["bot.receipt_confirmed",
                "{cook}: to'lovingiz qabul qilindi: {amount} so'm. Rahmat!",
                "{cook}: ваша оплата принята: {amount} сум. Спасибо!"],
            ["bot.receipt_rejected",
                "{cook} chekingizni qabul qilmadi. Mini App'da to'g'ri chekni qayta yuboring.",
                "{cook} не принял(а) ваш чек. Отправьте правильный чек ещё раз в Mini App."],
            ["bot.receipt_reason",
                "\nSabab: {reason}",
                "\nПричина: {reason}"],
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

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_type",
                table: "events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_type",
                table: "events",
                sql: "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked', 'receipt_uploaded', 'receipt_confirmed', 'receipt_rejected')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_type",
                table: "events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_type",
                table: "events",
                sql: "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked')");
        }
    }
}
