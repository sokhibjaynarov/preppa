using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot texts of step 7: the deadline summary (kitchen, packing, delivery lists), the platform bot's notes to the cook
    /// (late order, each new order, 30 minutes left, <c>/today</c>, <c>/summary</c>), the customers' 15-minute reminder
    /// and "cancelled by the cook" from the cook's bot, the owner alerts (menu not closing, summary not delivered) and
    /// "Qabul yopildi" on the group post. Shared rows, Uzbek (Latin) and Russian.
    /// </summary>
    public partial class DeadlineTexts : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Texts =
        [
            ["cook.summary.title", "{date}: deadline xulosasi", "{date}: итоги приёма заказов"],
            ["cook.summary.title_current", "{date}: joriy holat (qabul hali yopilmagan)", "{date}: текущее состояние (приём ещё открыт)"],
            ["cook.summary.totals", "Buyurtmalar: {orders} ta, jami {total} so'm", "Заказов: {orders}, всего {total} сум"],
            ["cook.summary.empty", "Buyurtma yo'q.", "Заказов нет."],
            ["cook.summary.kitchen", "Oshxona ro'yxati:", "Список для кухни:"],
            ["cook.summary.packing", "Qadoqlash ro'yxati:", "Список для упаковки:"],
            ["cook.summary.delivery", "Yetkazish ro'yxati:", "Список доставки:"],
            ["cook.summary.comment", "izoh: {comment}", "комментарий: {comment}"],
            ["cook.summary.gift", "sovg'a: {gift}", "подарок: {gift}"],
            ["cook.summary.office", "{office}: {orders} ta buyurtma", "{office}: заказов {orders}"],
            ["cook.summary.address", "Manzil: {address}", "Адрес: {address}"],
            ["cook.summary.contact", "Mas'ul: {contact}", "Ответственный: {contact}"],
            ["cook.summary.cash", "Naqd yig'iladi: {amount} so'm", "Собрать наличными: {amount} сум"],
            ["cook.late_order",
                "Qo'shimcha buyurtma ({date}): {name}, {office}: {items}. Jami {total} so'm.\nOshxona jami endi:\n{kitchen}",
                "Дополнительный заказ ({date}): {name}, {office}: {items}. Итого {total} сум.\nДля кухни теперь:\n{kitchen}"],
            ["cook.new_order",
                "Yangi buyurtma: {name}, {office}: {items}. Jami {total} so'm.",
                "Новый заказ: {name}, {office}: {items}. Итого {total} сум."],
            ["cook.deadline_soon",
                "Qabul {time} da yopiladi, 30 daqiqa qoldi. Hozircha {orders} ta buyurtma, jami {total} so'm.",
                "Приём закроется в {time}, осталось 30 минут. Пока заказов: {orders}, всего {total} сум."],
            ["cook.no_menu_today", "Bugun menyu yo'q.", "На сегодня меню нет."],
            ["cook.today", "{date}: {state}. Buyurtmalar: {orders} ta, jami {total} so'm.", "{date}: {state}. Заказов: {orders}, всего {total} сум."],
            ["cook.today.state.draft", "menyu qoralamada", "меню в черновике"],
            ["cook.today.state.scheduled", "menyu {time} da e'lon qilinadi", "меню будет опубликовано в {time}"],
            ["cook.today.state.open", "qabul ochiq, {time} gacha", "приём открыт до {time}"],
            ["cook.today.state.closed", "qabul yopilgan", "приём закрыт"],
            ["cook.today.state.delivered", "yetkazilgan", "доставлено"],
            ["cmd.today", "Bugungi holat", "Состояние на сегодня"],
            ["cmd.summary", "Joriy xulosa", "Текущие итоги"],
            ["bot.deadline_reminder",
                "{cook}: buyurtma qabuli {time} da yopiladi, 15 daqiqa qoldi.",
                "{cook}: приём заказов закроется в {time}, осталось 15 минут."],
            ["bot.order_cancelled_by_cook",
                "{cook} {date} kungi buyurtmangizni bekor qildi: {items}.",
                "{cook} отменил(а) ваш заказ на {date}: {items}."],
            ["owner.menu_close_failed",
                "{cook}: {date} menyusi {failures} marta ketma-ket yopilmadi. Oxirgi xato: {error}",
                "{cook}: меню на {date} не закрылось {failures} раза подряд. Последняя ошибка: {error}"],
            ["owner.summary_failed",
                "{cook}: {date} deadline xulosasi oshpazga yuborilmadi ({error}).",
                "{cook}: итоги приёма на {date} не доставлены повару ({error})."],
            ["menu_post.closed", "Qabul yopildi.", "Приём закрыт."],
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
