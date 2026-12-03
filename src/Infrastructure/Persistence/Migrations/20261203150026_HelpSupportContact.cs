using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HelpSupportContact : Migration
    {
        /// <summary>key, Uzbek (Latin), Russian: before, then with the support contact (SPEC "Buyruqlar": /help).</summary>
        private static readonly string[][] Before =
        [
            ["platform.help",
                "Oshpazim: uy oshpazlari uchun buyurtma platformasi. /start — ro'yxatdan o'tish va botingiz holati. Savol bo'lsa, shu yerga yozing.",
                "Oshpazim: платформа заказов для домашних поваров. /start — регистрация и статус вашего бота. Если есть вопрос, напишите сюда."],
            ["bot.help",
                "Menyu va buyurtmalar tugma orqali ochiladi. /menu — bugungi menyu, /orders — buyurtmalarim.",
                "Меню и заказы открываются кнопкой. /menu — меню на сегодня, /orders — мои заказы."],
        ];

        private static readonly string[][] After =
        [
            ["platform.help",
                "Oshpazim: uy oshpazlari uchun buyurtma platformasi. /start — ro'yxatdan o'tish va botingiz holati. Support: {support}",
                "Oshpazim: платформа заказов для домашних поваров. /start — регистрация и статус вашего бота. Support: {support}"],
            ["bot.help",
                "Menyu va buyurtmalar tugma orqali ochiladi. /menu — bugungi menyu, /orders — buyurtmalarim. Support: {support}",
                "Меню и заказы открываются кнопкой. /menu — меню на сегодня, /orders — мои заказы. Support: {support}"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => SetTexts(migrationBuilder, After);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => SetTexts(migrationBuilder, Before);

        /// <summary>Shared rows have cook_id NULL, which a key-value UpdateData cannot match.</summary>
        private static void SetTexts(MigrationBuilder migrationBuilder, string[][] templates)
        {
            foreach (var template in templates)
            {
                foreach (var (lang, text) in new[] { ("uz", template[1]), ("ru", template[2]) })
                {
                    migrationBuilder.Sql(
                        $"UPDATE message_templates SET text = '{text.Replace("'", "''", StringComparison.Ordinal)}' "
                        + $"WHERE cook_id IS NULL AND key = '{template[0]}' AND lang = '{lang}';");
                }
            }
        }
    }
}
