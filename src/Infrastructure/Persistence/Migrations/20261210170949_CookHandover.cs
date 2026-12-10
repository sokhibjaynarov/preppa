using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §5): the <c>cook_handover</c> invite
    /// (<c>h_</c>) names its cook and may carry the expected phone; one open link per cook; the platform bot's
    /// registration draft gets a handover step.
    /// </summary>
    public partial class CookHandover : Migration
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
                    { "owner.cook_handover_accepted", "uz", "Oshpaz {cook} topshirib olindi: egasi {owner}. Bot hali yaratilmagan." },
                    { "owner.cook_handover_accepted", "ru", "Повар {cook} передан: владелец {owner}. Бот ещё не создан." },
                    { "owner.cook_handover_accepted", "en", "The cook {cook} has been handed over: owner {owner}. The bot has not been created yet." },
                    { "owner.open_cook_button", "uz", "Oshpazni ochish" },
                    { "owner.open_cook_button", "ru", "Открыть повара" },
                    { "owner.open_cook_button", "en", "Open the cook" },
                    { "platform.handover_done", "uz", "Tabriklaymiz, {name}! {cook} endi sizniki, sinov davri {trial_days} kun. Endi botingizni yarating: tugmani bosing va Telegram'da tasdiqlang." },
                    { "platform.handover_done", "ru", "Поздравляем, {name}! {cook} теперь ваша кухня, пробный период — {trial_days} дн. Теперь создайте своего бота: нажмите кнопку и подтвердите в Telegram." },
                    { "platform.handover_done", "en", "Congratulations, {name}! {cook} is now yours, with a {trial_days}-day trial. Now create your bot: tap the button and confirm in Telegram." },
                    { "platform.handover_has_cook", "uz", "Sizda allaqachon oshpaz hisobi bor. Bu havola boshqa oshpaz uchun: admin'dan so'rang." },
                    { "platform.handover_has_cook", "ru", "У вас уже есть аккаунт повара. Эта ссылка для другого повара: обратитесь к администратору." },
                    { "platform.handover_has_cook", "en", "You already have a cook account. This link is for another cook: ask the admin." },
                    { "platform.handover_invalid", "uz", "Bu havola eskirgan, ishlatilgan yoki bekor qilingan. Admin'dan yangi havola so'rang." },
                    { "platform.handover_invalid", "ru", "Эта ссылка устарела, уже использована или отменена. Попросите у администратора новую." },
                    { "platform.handover_invalid", "en", "This link has expired, has already been used or was cancelled. Ask the admin for a new one." },
                    { "platform.handover_phone_mismatch", "uz", "Bu havola boshqa telefon raqami uchun yaratilgan. Oshpaz uni o'z raqami bilan ochishi kerak; bo'lmasa admin'dan yangi havola so'rang." },
                    { "platform.handover_phone_mismatch", "ru", "Эта ссылка создана для другого номера телефона. Повар должен открыть её со своим номером; иначе попросите у администратора новую." },
                    { "platform.handover_phone_mismatch", "en", "This link was made for another phone number. The cook must open it with their own number; otherwise ask the admin for a new link." },
                    { "platform.handover_welcome", "uz", "Assalomu alaykum! Siz uchun «{name}» tayyorlab qo'yilgan: menyu, taomlar va sozlamalar tayyor. Egasi bo'lish uchun pastdagi tugma orqali telefon raqamingizni yuboring." },
                    { "platform.handover_welcome", "ru", "Здравствуйте! Для вас подготовлена кухня «{name}»: меню, блюда и настройки готовы. Чтобы стать её владельцем, отправьте свой номер телефона кнопкой ниже." },
                    { "platform.handover_welcome", "en", "Hello! “{name}” has been prepared for you: the menu, dishes and settings are ready. To become its owner, send your phone number with the button below." }
                });

            // Owners no longer get a "create the bot" request (spec §13a.4): the new-cook alert stops offering one.
            TemplateTextChanges.Up(migrationBuilder, this);

            migrationBuilder.DropCheckConstraint(
                name: "ck_invites_type",
                table: "invites");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cook_registrations_step",
                table: "cook_registrations");

            migrationBuilder.AddColumn<long>(
                name: "cook_id",
                table: "invites",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "expected_phone",
                table: "invites",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "handover_invite_id",
                table: "cook_registrations",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_invites_open_handover",
                table: "invites",
                column: "cook_id",
                unique: true,
                filter: "type = 'cook_handover' AND used_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invites_cook_id",
                table: "invites",
                sql: "(type = 'cook_handover') = (cook_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invites_expected_phone",
                table: "invites",
                sql: "expected_phone IS NULL OR (type = 'cook_handover' AND expected_phone ~ '^\\+[1-9][0-9]{7,14}$')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invites_type",
                table: "invites",
                sql: "type IN ('cook', 'admin', 'cook_handover')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cook_registrations_step",
                table: "cook_registrations",
                sql: "step IN ('name', 'phone', 'district', 'photo', 'handover_phone')");

            migrationBuilder.AddForeignKey(
                name: "fk_invites_cooks_cook_id",
                table: "invites",
                column: "cook_id",
                principalTable: "cooks",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            TemplateTextChanges.Down(migrationBuilder, this);
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('owner.cook_handover_accepted', 'owner.open_cook_button', 'platform.handover_done', 'platform.handover_has_cook', 'platform.handover_invalid', 'platform.handover_phone_mismatch', 'platform.handover_welcome');");

            // The old checks know neither the handover type nor its step: those rows go first.
            migrationBuilder.Sql("DELETE FROM cook_registrations WHERE step = 'handover_phone';");
            migrationBuilder.Sql("DELETE FROM invites WHERE type = 'cook_handover';");

            migrationBuilder.DropForeignKey(
                name: "fk_invites_cooks_cook_id",
                table: "invites");

            migrationBuilder.DropIndex(
                name: "ux_invites_open_handover",
                table: "invites");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invites_cook_id",
                table: "invites");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invites_expected_phone",
                table: "invites");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invites_type",
                table: "invites");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cook_registrations_step",
                table: "cook_registrations");

            migrationBuilder.DropColumn(
                name: "cook_id",
                table: "invites");

            migrationBuilder.DropColumn(
                name: "expected_phone",
                table: "invites");

            migrationBuilder.DropColumn(
                name: "handover_invite_id",
                table: "cook_registrations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invites_type",
                table: "invites",
                sql: "type IN ('cook', 'admin')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cook_registrations_step",
                table: "cook_registrations",
                sql: "step IN ('name', 'phone', 'district', 'photo')");
        }
    }
}
