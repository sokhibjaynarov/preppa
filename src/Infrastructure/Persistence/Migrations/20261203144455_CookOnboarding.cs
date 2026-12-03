using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CookOnboarding : Migration
    {
        /// <summary>New shared bot texts (cook_id NULL): key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] NewTemplates =
        [
            ["platform.ask_name",
                "Ismingiz yoki oshxonangiz nomini yozing. U botingiz nomi bo'ladi (64 belgigacha).",
                "Напишите ваше имя или название кухни. Это будет имя вашего бота (до 64 символов)."],
            ["platform.name_invalid",
                "Nom 1 dan 64 belgigacha bo'lsin. Qaytadan yozing.",
                "Имя должно быть от 1 до 64 символов. Напишите ещё раз."],
            ["platform.ask_phone",
                "Telefon raqamingizni pastdagi tugma orqali yuboring.",
                "Отправьте свой номер телефона кнопкой ниже."],
            ["platform.phone_button", "Telefonimni yuborish", "Отправить мой телефон"],
            ["platform.phone_invalid",
                "Faqat o'z raqamingizni pastdagi tugma orqali yuboring.",
                "Отправьте только свой номер кнопкой ниже."],
            ["platform.ask_district",
                "Qaysi tumandansiz? Yozib yuboring.",
                "В каком вы районе? Напишите."],
            ["platform.district_invalid",
                "Tuman nomi 1 dan 64 belgigacha bo'lsin.",
                "Название района должно быть от 1 до 64 символов."],
            ["platform.ask_photo",
                "Oshxonangiz yoki o'zingizning rasmingizni yuboring. U botingiz rasmi bo'ladi.",
                "Отправьте фото вашей кухни или своё фото. Это будет фото вашего бота."],
            ["platform.photo_invalid",
                "Iltimos, rasm yuboring.",
                "Пожалуйста, отправьте фото."],
        ];

        /// <summary>Changed shared texts: key, Uzbek (Latin), Russian.</summary>
        private static readonly string[][] ChangedTemplates =
        [
            ["platform.register_button", "Men oshpazman", "Я повар"],
            ["owner.unmatched_bot",
                "@{username} boti yaratildi (yaratuvchi Telegram ID: {creator}), lekin uni kutayotgan so'rov topilmadi: bog'lanmadi.",
                "Бот @{username} создан (Telegram ID создателя: {creator}), но ожидающего запроса нет: не привязан."],
        ];

        /// <summary>Texts of the step 4 owner "which cook?" choice, which is gone: a bot links only through a request.</summary>
        private static readonly string[][] RemovedTemplates =
        [
            ["owner.no_cook_for_bot",
                "@{username} boti yaratildi, lekin botsiz oshpaz yo'q.",
                "Бот @{username} создан, но поваров без бота нет."],
            ["owner.bot_bound",
                "@{username} boti {name} oshpaziga bog'landi.",
                "Бот @{username} привязан к повару {name}."],
        ];

        private static readonly string[][] PreviousTemplates =
        [
            ["platform.register_button", "Ro'yxatdan o'tish", "Зарегистрироваться"],
            ["owner.unmatched_bot",
                "@{username} boti yaratildi, lekin hech bir oshpazga bog'lanmadi. Qaysi oshpazniki?",
                "Бот @{username} создан, но не привязан ни к одному повару. Чей это бот?"],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Not a rename: the suggested username moves to bot_creation_requests, the photo is new.
            migrationBuilder.DropColumn(
                name: "requested_bot_username",
                table: "cooks");

            migrationBuilder.AddColumn<string>(
                name: "photo_file_id",
                table: "cooks",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bot_creation_requests",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    creator_telegram_id = table.Column<long>(type: "bigint", nullable: false),
                    suggested_username = table.Column<string>(type: "text", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bot_creation_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_bot_creation_requests_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_registrations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    step = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: true),
                    invite_token = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    district = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_registrations", x => x.id);
                    table.CheckConstraint("ck_cook_registrations_phone_e164", "phone IS NULL OR phone ~ '^\\+[1-9][0-9]{7,14}$'");
                    table.CheckConstraint("ck_cook_registrations_step", "step IN ('name', 'phone', 'district', 'photo')");
                    table.ForeignKey(
                        name: "fk_cook_registrations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "group_link_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    token = table.Column<string>(type: "text", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_link_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_group_link_tokens_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bot_creation_requests_cook_id",
                table: "bot_creation_requests",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_bot_creation_requests_creator_telegram_id",
                table: "bot_creation_requests",
                column: "creator_telegram_id");

            migrationBuilder.CreateIndex(
                name: "ix_cook_registrations_user_id",
                table: "cook_registrations",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_group_link_tokens_cook_id",
                table: "group_link_tokens",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_link_tokens_token",
                table: "group_link_tokens",
                column: "token",
                unique: true);

            InsertTexts(migrationBuilder, NewTemplates);
            SetTexts(migrationBuilder, ChangedTemplates);
            foreach (var template in RemovedTemplates)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{template[0]}';");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bot_creation_requests");

            migrationBuilder.DropTable(
                name: "cook_registrations");

            migrationBuilder.DropTable(
                name: "group_link_tokens");

            migrationBuilder.DropColumn(
                name: "photo_file_id",
                table: "cooks");

            migrationBuilder.AddColumn<string>(
                name: "requested_bot_username",
                table: "cooks",
                type: "text",
                nullable: true);

            foreach (var template in NewTemplates)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{template[0]}';");
            }

            SetTexts(migrationBuilder, PreviousTemplates);
            InsertTexts(migrationBuilder, RemovedTemplates);
        }

        private static void InsertTexts(MigrationBuilder migrationBuilder, string[][] templates)
        {
            foreach (var template in templates)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[,] { { template[0], "uz", template[1] }, { template[0], "ru", template[2] } });
            }
        }

        private static void SetTexts(MigrationBuilder migrationBuilder, string[][] templates)
        {
            foreach (var template in templates)
            {
                foreach (var (lang, text) in new[] { ("uz", template[1]), ("ru", template[2]) })
                {
                    // Shared rows have cook_id NULL, which a key-value UpdateData cannot match.
                    migrationBuilder.Sql(
                        $"UPDATE message_templates SET text = '{text.Replace("'", "''", StringComparison.Ordinal)}' "
                        + $"WHERE cook_id IS NULL AND key = '{template[0]}' AND lang = '{lang}';");
                }
            }
        }
    }
}
