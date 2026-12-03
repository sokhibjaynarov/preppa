using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BotProvisioning : Migration
    {
        /// <summary>Shared bot texts (cook_id NULL): key, Uzbek (Latin), Russian. Plain text, no parse mode.</summary>
        private static readonly string[][] Templates =
        [
            ["platform.welcome",
                "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu ofis guruhiga chiqadi, buyurtmalar, bonus va qarzlar o'zi hisoblanadi.",
                "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу офиса, заказы, бонусы и долги считаются сами."],
            ["platform.register_button", "Ro'yxatdan o'tish", "Зарегистрироваться"],
            ["platform.registered",
                "Tabriklaymiz, {name}! Siz ro'yxatdan o'tdingiz, sinov davri {trial_days} kun. Endi botingizni yarating: tugmani bosing va Telegram'da tasdiqlang.",
                "Поздравляем, {name}! Вы зарегистрированы, пробный период {trial_days} дней. Теперь создайте своего бота: нажмите кнопку и подтвердите в Telegram."],
            ["platform.create_bot_button", "Botimni yaratish", "Создать моего бота"],
            ["platform.bot_pending",
                "Siz ro'yxatdan o'tgansiz, lekin botingiz hali yaratilmagan. Tugmani bosing va Telegram'da tasdiqlang.",
                "Вы зарегистрированы, но бот ещё не создан. Нажмите кнопку и подтвердите в Telegram."],
            ["platform.bot_ready",
                "Botingiz tayyor: @{username}. Uni ofis guruhiga qo'shing: menyu shu guruhga chiqadi.",
                "Ваш бот готов: @{username}. Добавьте его в группу офиса: меню будет выходить в эту группу."],
            ["platform.add_to_group_button", "Guruhga qo'shish", "Добавить в группу"],
            ["platform.invite_invalid",
                "Taklif havolasi yaroqsiz, ishlatilgan yoki muddati o'tgan.",
                "Ссылка-приглашение недействительна, уже использована или истекла."],
            ["platform.admin_added",
                "Siz admin panelga support sifatida qo'shildingiz.",
                "Вы добавлены в админ-панель как support."],
            ["platform.help",
                "Oshpazim: uy oshpazlari uchun buyurtma platformasi. /start — ro'yxatdan o'tish va botingiz holati. Savol bo'lsa, shu yerga yozing.",
                "Oshpazim: платформа заказов для домашних поваров. /start — регистрация и статус вашего бота. Если есть вопрос, напишите сюда."],
            ["owner.new_cook",
                "Yangi oshpaz ro'yxatdan o'tdi: {name} (manba: {source}). Botini o'zingiz yaratmoqchi bo'lsangiz, tugmani bosing.",
                "Зарегистрировался новый повар: {name} (источник: {source}). Чтобы создать его бота самому, нажмите кнопку."],
            ["owner.unmatched_bot",
                "@{username} boti yaratildi, lekin hech bir oshpazga bog'lanmadi. Qaysi oshpazniki?",
                "Бот @{username} создан, но не привязан ни к одному повару. Чей это бот?"],
            ["owner.no_cook_for_bot",
                "@{username} boti yaratildi, lekin botsiz oshpaz yo'q.",
                "Бот @{username} создан, но поваров без бота нет."],
            ["owner.bot_bound",
                "@{username} boti {name} oshpaziga bog'landi.",
                "Бот @{username} привязан к повару {name}."],
            ["owner.bot_removed",
                "{cook}: bot \"{group}\" guruhidan chiqarildi.",
                "{cook}: бота удалили из группы \"{group}\"."],
            ["owner.token_revoked",
                "{cook}: @{username} botining tokeni ishlamayapti. Bot to'xtagan.",
                "{cook}: токен бота @{username} не работает. Бот остановлен."],
            ["cook.bot_removed",
                "Botingiz \"{group}\" guruhidan chiqarildi. Menyu endi bu guruhga chiqmaydi.",
                "Вашего бота удалили из группы \"{group}\". Меню больше не будет выходить в эту группу."],
            ["cook.group_linked",
                "Botingiz \"{group}\" guruhiga ulandi.",
                "Ваш бот подключён к группе \"{group}\"."],
            ["bot.description",
                "{name} — uy ovqatlari. Bugungi menyuni ko'ring va ofisingizga buyurtma bering.",
                "{name} — домашняя еда. Смотрите меню на сегодня и заказывайте в офис."],
            ["bot.short_description",
                "{name}: bugungi menyu va buyurtma",
                "{name}: меню на сегодня и заказ"],
            ["bot.start",
                "Assalomu alaykum! {name} botiga xush kelibsiz. Bugungi menyuni ochish uchun tugmani bosing.",
                "Здравствуйте! Добро пожаловать в бот {name}. Нажмите кнопку, чтобы открыть меню на сегодня."],
            ["bot.open_menu_button", "Menyuni ochish", "Открыть меню"],
            ["bot.orders",
                "Buyurtmalaringizni ko'rish uchun tugmani bosing.",
                "Нажмите кнопку, чтобы посмотреть ваши заказы."],
            ["bot.orders_button", "Buyurtmalarim", "Мои заказы"],
            ["bot.help",
                "Menyu va buyurtmalar tugma orqali ochiladi. /menu — bugungi menyu, /orders — buyurtmalarim.",
                "Меню и заказы открываются кнопкой. /menu — меню на сегодня, /orders — мои заказы."],
            ["bot.menu_button", "Menyu", "Меню"],
            ["cmd.start", "Boshlash", "Начать"],
            ["cmd.menu", "Bugungi menyu", "Меню на сегодня"],
            ["cmd.orders", "Mening buyurtmalarim", "Мои заказы"],
            ["cmd.help", "Yordam", "Помощь"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots");

            migrationBuilder.AddColumn<string>(
                name: "requested_bot_username",
                table: "cooks",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "has_main_web_app",
                table: "cook_bots",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "telegram_updates",
                columns: table => new
                {
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    update_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_telegram_updates", x => new { x.bot_id, x.update_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots",
                column: "cook_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_telegram_updates_created_at",
                table: "telegram_updates",
                column: "created_at");

            foreach (var template in Templates)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { template[0], "uz", template[1] }, { template[0], "ru", template[2] } });
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var template in Templates)
            {
                migrationBuilder.Sql(
                    $"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{template[0]}';");
            }

            migrationBuilder.DropTable(
                name: "telegram_updates");

            migrationBuilder.DropIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots");

            migrationBuilder.DropColumn(
                name: "requested_bot_username",
                table: "cooks");

            migrationBuilder.DropColumn(
                name: "has_main_web_app",
                table: "cook_bots");

            migrationBuilder.CreateIndex(
                name: "ix_cook_bots_cook_id",
                table: "cook_bots",
                column: "cook_id");
        }
    }
}
