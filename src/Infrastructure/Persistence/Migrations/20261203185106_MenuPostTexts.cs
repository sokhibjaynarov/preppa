using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot texts of the group menu post (SPEC "Menyu posti") and of the cook's alerts about it. Shared rows (cook_id
    /// NULL), Uzbek (Latin) and Russian. Plain text: posts are sent without parse mode.
    /// </summary>
    public partial class MenuPostTexts : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] Texts =
        [
            ["menu_post.title", "🍽 {date} menyusi", "🍽 Меню на {date}"],
            ["menu_post.dish", "• {name} — {price} so'm", "• {name} — {price} сум"],
            ["menu_post.left", " (qoldi {count})", " (осталось {count})"],
            ["menu_post.sold_out", " — tugadi", " — закончилось"],
            ["menu_post.deadline", "Buyurtma: {time} gacha", "Заказ до {time}"],
            ["menu_post.delivery", "Yetkazish: {from}–{to}", "Доставка: {from}–{to}"],
            ["menu_post.button", "Buyurtma berish", "Заказать"],
            ["menu_post.bonus.free_delivery",
                "{office}: {count}/{threshold} — yana {left} ta buyurtma bo'lsa, yetkazish tekin",
                "{office}: {count}/{threshold} — ещё {left} заказ(а), и доставка бесплатно"],
            ["menu_post.bonus.free_delivery.reached",
                "{office}: {count}/{threshold} — yetkazish tekin ✅",
                "{office}: {count}/{threshold} — доставка бесплатно ✅"],
            ["menu_post.bonus.gift",
                "{office}: {count}/{threshold} — yana {left} ta buyurtma bo'lsa, har kishiga {gift}",
                "{office}: {count}/{threshold} — ещё {left} заказ(а), и каждому {gift}"],
            ["menu_post.bonus.gift.reached",
                "{office}: {count}/{threshold} — har kishiga {gift} ✅",
                "{office}: {count}/{threshold} — каждому {gift} ✅"],
            ["menu_post.bonus.discount",
                "{office}: {count}/{threshold} — yana {left} ta buyurtma bo'lsa, {percent}% chegirma",
                "{office}: {count}/{threshold} — ещё {left} заказ(а), и скидка {percent}%"],
            ["menu_post.bonus.discount.reached",
                "{office}: {count}/{threshold} — {percent}% chegirma ✅",
                "{office}: {count}/{threshold} — скидка {percent}% ✅"],
            ["cook.menu_post_failed.forbidden",
                "Menyu posti \"{group}\" guruhiga chiqmadi: bot guruhda yo'q yoki yozish taqiqlangan. Tuzatib, panelda \"Qayta yuborish\"ni bosing.",
                "Пост меню не вышел в группе \"{group}\": бота нет в группе или ему запрещено писать. Исправьте и нажмите в панели \"Отправить снова\" (Qayta yuborish)."],
            ["cook.menu_post_failed.not_found",
                "Menyu posti \"{group}\" guruhiga chiqmadi: Telegram guruhni topmadi ({code}). Panelda \"Qayta yuborish\"ni bosing.",
                "Пост меню не вышел в группе \"{group}\": Telegram не нашёл группу ({code}). Нажмите в панели \"Отправить снова\" (Qayta yuborish)."],
            ["cook.menu_post_failed.attempts",
                "Menyu posti \"{group}\" guruhiga chiqmadi: Telegram 5 marta javob bermadi. Panelda \"Qayta yuborish\"ni bosing.",
                "Пост меню не вышел в группе \"{group}\": Telegram не ответил 5 раз. Нажмите в панели \"Отправить снова\" (Qayta yuborish)."],
            ["cook.menu_post_failed.deadline",
                "Menyu posti \"{group}\" guruhiga chiqmadi: qabul vaqti o'tib ketgan edi.",
                "Пост меню не вышел в группе \"{group}\": время приёма заказов уже прошло."],
            ["cook.menu_not_published",
                "{date} menyusi e'lon qilinmadi: e'lon vaqti kelganda qabul vaqti ({deadline}) o'tib ketgan edi. Menyu qoralamaga qaytdi.",
                "Меню на {date} не опубликовано: когда пришло время публикации, приём заказов ({deadline}) уже закончился. Меню вернулось в черновики."],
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
