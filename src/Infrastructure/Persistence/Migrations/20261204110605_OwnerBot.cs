using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 8: <c>alert_throttles</c> (owner alerts that repeat at most once per interval, e.g. the webhook health
    /// alert) and the owner bot's texts: the nightly report, <c>/stats</c>, <c>/cook</c>, <c>/errors</c>,
    /// <c>/trials</c>, the webhook alert, and the cook's note when a scheduled menu is not published because the
    /// account is suspended. Shared rows, Uzbek (Latin) and Russian.
    /// </summary>
    public partial class OwnerBot : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Texts =
        [
            ["owner.report.title", "Bugun, {date}", "Сегодня, {date}"],
            ["owner.report.totals",
                "Faol oshpazlar: {active}/{cooks} | Buyurtmalar: {orders} | GMV: {gmv} so'm",
                "Активные повара: {active}/{cooks} | Заказы: {orders} | GMV: {gmv} сум"],
            ["owner.report.cook", "{mark}  {cook}: {orders} buyurtma{offices}", "{mark}  {cook}: заказов {orders}{offices}"],
            ["owner.report.no_menu_days", ", {days} ish kunidan beri menyu yo'q", ", нет меню рабочих дней: {days}"],
            ["owner.report.day_off", ", dam olish kuni", ", выходной"],
            ["owner.report.no_cooks", "Oshpazlar yo'q.", "Поваров нет."],
            ["owner.report.trials", "Sinov tugayapti: {list}", "Пробный период заканчивается: {list}"],
            ["owner.report.trial_item", "{cook} ({days} kun)", "{cook} ({days} дн.)"],
            ["owner.report.errors", "Xatolar: {errors} (bot guruhdan chiqarilgan: {removed})", "Ошибки: {errors} (бот удалён из группы: {removed})"],
            ["owner.stats",
                "Bugun, {date}: faol oshpazlar {active}/{cooks}, buyurtmalar {orders}, GMV {gmv} so'm\n7 kun: haftalik faol {weekly}/{cooks}, buyurtmalar {orders7}, GMV {gmv7} so'm\nSinovda: {trials} | MRR: {mrr} so'm",
                "Сегодня, {date}: активные повара {active}/{cooks}, заказы {orders}, GMV {gmv} сум\n7 дней: активны за неделю {weekly}/{cooks}, заказы {orders7}, GMV {gmv7} сум\nНа пробном: {trials} | MRR: {mrr} сум"],
            ["owner.cook.usage", "Yozing: /cook <ism yoki telefon>", "Напишите: /cook <имя или телефон>"],
            ["owner.cook.not_found", "Topilmadi: {query}", "Не найдено: {query}"],
            ["owner.cook.many", "{count} ta oshpaz topildi, aniqroq yozing:\n{list}", "Найдено поваров: {count}, уточните:\n{list}"],
            ["owner.cook.card",
                "{cook} — {status}\nTelefon: {phone}\nTuman: {district}\nTarif: {plan} | Sinov tugashi: {trial}\n7 kun: {orders} buyurtma | Ketma-ket faol kunlar: {streak}\nOxirgi faollik: {last}",
                "{cook} — {status}\nТелефон: {phone}\nРайон: {district}\nТариф: {plan} | Конец пробного: {trial}\n7 дней: заказов {orders} | Активных дней подряд: {streak}\nПоследняя активность: {last}"],
            ["owner.status.trial", "sinovda", "пробный период"],
            ["owner.status.active", "faol", "активен"],
            ["owner.status.past_due", "to'lov kechikkan", "просрочена оплата"],
            ["owner.status.suspended", "to'xtatilgan", "приостановлен"],
            ["owner.status.churned", "ketgan", "ушёл"],
            ["owner.errors.title", "Oxirgi xatolar:", "Последние ошибки:"],
            ["owner.errors.item", "{time} {bot}: {method} {code} {description}", "{time} {bot}: {method} {code} {description}"],
            ["owner.errors.none", "Xato yo'q.", "Ошибок нет."],
            ["owner.platform_bot", "platforma boti", "бот платформы"],
            ["owner.trials.title", "Sinovdagi oshpazlar:", "Повара на пробном периоде:"],
            ["owner.trials.item", "{cook}: {days} kun qoldi ({date} gacha)", "{cook}: осталось {days} дн. (до {date})"],
            ["owner.trials.item_over", "{cook}: sinov {date} da tugagan", "{cook}: пробный период закончился {date}"],
            ["owner.trials.item_open", "{cook}: muddat belgilanmagan", "{cook}: срок не задан"],
            ["owner.trials.none", "Sinovda oshpaz yo'q.", "Поваров на пробном периоде нет."],
            ["owner.webhook_unhealthy",
                "{bot} webhook'ida muammo: {pending} ta kutayotgan update, oxirgi xato: {error}",
                "Проблема с вебхуком {bot}: ожидающих обновлений {pending}, последняя ошибка: {error}"],
            ["cook.menu_not_published_suspended",
                "{date} menyusi e'lon qilinmadi: hisobingiz to'xtatilgan. Savollar uchun /help",
                "Меню на {date} не опубликовано: аккаунт приостановлен. Вопросы: /help"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_throttles",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_throttles", x => x.key);
                });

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
            migrationBuilder.DropTable(
                name: "alert_throttles");

            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }
        }
    }
}
