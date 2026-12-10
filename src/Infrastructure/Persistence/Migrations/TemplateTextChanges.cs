using Microsoft.EntityFrameworkCore.Migrations;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Conventions;

namespace Oshpazim.Infrastructure.Persistence.Migrations;

/// <summary>A shared bot template text a migration changes: from the standard text before it to the new standard.</summary>
public sealed record TemplateTextChange(string Key, Language Lang, string Old, string New);

/// <summary>
/// Shared template texts changed by migrations (owner's decision, step 15). A row changes only while it still has the old
/// standard text: a text the owner edited in the admin panel stays, and <see cref="DatabaseMigrator"/> logs a warning for
/// each one it kept. Such a migration is listed in <see cref="ByMigration"/> and its <c>Up</c>/<c>Down</c> call
/// <see cref="Up"/>/<see cref="Down"/> (an unlisted one fails); the new texts go into <c>DefaultTemplates</c> in the same
/// commit (<c>DefaultTemplatesTests</c>). The entry of a released migration is history and is never edited: databases
/// already ran it, so a later change to the same text is a new migration with its own entry (old = this one's new).
/// </summary>
public static class TemplateTextChanges
{
    public static IReadOnlyDictionary<Type, IReadOnlyList<TemplateTextChange>> ByMigration { get; } =
        new Dictionary<Type, IReadOnlyList<TemplateTextChange>>
        {
            // Cook handover PR2 (§13a.4): owners get no create-bot request, so the new-cook alert offers none.
            [typeof(CookHandover)] =
            [
                new(
                    "owner.new_cook", Language.Uz,
                    "Yangi oshpaz ro'yxatdan o'tdi: {name} (manba: {source}). Botini o'zingiz yaratmoqchi bo'lsangiz, tugmani bosing.",
                    "Yangi oshpaz ro'yxatdan o'tdi: {name} (manba: {source}). Botini oshpazning o'zi yaratadi."),
                new(
                    "owner.new_cook", Language.Ru,
                    "Зарегистрировался новый повар: {name} (источник: {source}). Чтобы создать его бота самому, нажмите кнопку.",
                    "Зарегистрировался новый повар: {name} (источник: {source}). Бота повар создаёт сам."),
                new(
                    "owner.new_cook", Language.En,
                    "A new cook has registered: {name} (source: {source}). To create their bot yourself, tap the button.",
                    "A new cook has registered: {name} (source: {source}). The cook creates their bot themselves."),
            ],

            // 19-qadam: the address bonuses are gone; the welcome names the delivery fee instead.
            [typeof(DeliveryTermsAndPickup)] =
            [
                new(
                    "platform.welcome", Language.Uz,
                    "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu mijozlaringiz guruhiga chiqadi, buyurtmalar, bonus va to'lovlar o'zi hisoblanadi.",
                    "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu mijozlaringiz guruhiga chiqadi, buyurtmalar, yetkazish narxi va to'lovlar o'zi hisoblanadi."),
                new(
                    "platform.welcome", Language.Ru,
                    "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу ваших клиентов, заказы, бонусы и оплаты считаются сами.",
                    "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу ваших клиентов, заказы, доставка и оплаты считаются сами."),
                new(
                    "platform.welcome", Language.En,
                    "Hello! This is Oshpazim — an ordering platform for home cooks. Once you register, you get your own bot: the menu is posted to your customers' group, and orders, bonuses and payments are counted automatically.",
                    "Hello! This is Oshpazim — an ordering platform for home cooks. Once you register, you get your own bot: the menu is posted to your customers' group, and orders, delivery fees and payments are counted automatically."),
            ],

            // D1: entrance, floor and apartment labelled like the Mini App ("kirish 2", "4 этаж", "xonadon 17").
            [typeof(AddressDetailTexts)] =
            [
                new("cook.summary.entrance", Language.Uz, "{value}-kirish", "kirish {value}"),
                new("cook.summary.apartment", Language.Uz, "{value}-xonadon", "xonadon {value}"),
                new("cook.summary.floor", Language.Ru, "этаж {value}", "{value} этаж"),
            ],

            // D4: the weekly reminder says where to turn it off (the Mini App's "Profil" / "Профиль" tab).
            [typeof(CustomerDebtReminderOptOut)] =
            [
                new(
                    "bot.debt_reminder", Language.Uz,
                    "{cook}: eslatma. Qarzingiz {amount} so'm.{card}",
                    "{cook}: eslatma. Qarzingiz {amount} so'm.{card}\n\nBu eslatmani Mini App → Profil'da o'chirishingiz mumkin."),
                new(
                    "bot.debt_reminder", Language.Ru,
                    "{cook}: напоминание. Ваш долг {amount} сум.{card}",
                    "{cook}: напоминание. Ваш долг {amount} сум.{card}\n\nОтключить это напоминание можно в Mini App → Профиль."),
            ],

            // Russian counts read right for any number (review of step 15): "ещё 1 заказ(а)" and "21 дней" are gone.
            [typeof(RussianCountTexts)] =
            [
                new(
                    "menu_post.bonus.discount", Language.Ru,
                    "{address}: {count}/{threshold} — ещё {left} заказ(а), и скидка {percent}%",
                    "{address}: {count}/{threshold} — до скидки {percent}% ещё {left}"),
                new(
                    "menu_post.bonus.free_delivery", Language.Ru,
                    "{address}: {count}/{threshold} — ещё {left} заказ(а), и доставка бесплатно",
                    "{address}: {count}/{threshold} — до бесплатной доставки ещё {left}"),
                new(
                    "menu_post.bonus.gift", Language.Ru,
                    "{address}: {count}/{threshold} — ещё {left} заказ(а), и каждому {gift}",
                    "{address}: {count}/{threshold} — до подарка ({gift} каждому) ещё {left}"),
                new(
                    "platform.registered", Language.Ru,
                    "Поздравляем, {name}! Вы зарегистрированы, пробный период {trial_days} дней. Теперь создайте своего бота: нажмите кнопку и подтвердите в Telegram.",
                    "Поздравляем, {name}! Вы зарегистрированы, пробный период — {trial_days} дн. Теперь создайте своего бота: нажмите кнопку и подтвердите в Telegram."),
            ],

            // Cook messages come from the cook's own bot (owner, 2026-12-07): the cook opens it and presses Start first.
            [typeof(CookChatAccess)] =
            [
                new(
                    "platform.bot_ready", Language.Uz,
                    "Botingiz tayyor: @{username}. Uni mijozlaringiz guruhiga qo'shing: menyu shu guruhga chiqadi.",
                    "Botingiz tayyor: @{username}. Avval uni oching va Start bosing: xulosa, buyurtmalar va eslatmalar shu botga keladi. Keyin uni mijozlaringiz guruhiga qo'shing: menyu shu guruhga chiqadi."),
                new(
                    "platform.bot_ready", Language.Ru,
                    "Ваш бот готов: @{username}. Добавьте его в группу ваших клиентов: меню будет выходить в эту группу.",
                    "Ваш бот готов: @{username}. Сначала откройте его и нажмите «Запустить» (Start): итоги, заказы и напоминания будут приходить в этот бот. Затем добавьте его в группу ваших клиентов: меню будет выходить в эту группу."),
            ],

            // Credit ("nasiya") is gone (owner, 2026-12-07): the welcome speaks of payments, not debts.
            [typeof(RemoveCredit)] =
            [
                new(
                    "platform.welcome", Language.Uz,
                    "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu mijozlaringiz guruhiga chiqadi, buyurtmalar, bonus va qarzlar o'zi hisoblanadi.",
                    "Assalomu alaykum! Bu Oshpazim — uy oshpazlari uchun buyurtma platformasi. Ro'yxatdan o'tsangiz, o'z botingiz bo'ladi: menyu mijozlaringiz guruhiga chiqadi, buyurtmalar, bonus va to'lovlar o'zi hisoblanadi."),
                new(
                    "platform.welcome", Language.Ru,
                    "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу ваших клиентов, заказы, бонусы и долги считаются сами.",
                    "Здравствуйте! Это Oshpazim — платформа заказов для домашних поваров. После регистрации у вас будет свой бот: меню выходит в группу ваших клиентов, заказы, бонусы и оплаты считаются сами."),
            ],

            // English is the third language (step 18): the language question names it too.
            [typeof(English)] =
            [
                new("bot.language_prompt", Language.Uz, OldLanguagePrompt, NewLanguagePrompt),
                new("bot.language_prompt", Language.Ru, OldLanguagePrompt, NewLanguagePrompt),
                new("platform.language_prompt", Language.Uz, OldLanguagePrompt, NewLanguagePrompt),
                new("platform.language_prompt", Language.Ru, OldLanguagePrompt, NewLanguagePrompt),
            ],
        };

    private const string OldLanguagePrompt = "Tilni tanlang / Выберите язык";

    private const string NewLanguagePrompt = "Tilni tanlang / Выберите язык / Choose a language";

    /// <summary>Old → new on every listed row that still has the old text.</summary>
    public static void Up(MigrationBuilder builder, Migration migration)
    {
        foreach (var change in Of(migration))
        {
            builder.Sql(Update(change, from: change.Old, to: change.New));
        }
    }

    /// <summary>New → old on every listed row that still has the new text.</summary>
    public static void Down(MigrationBuilder builder, Migration migration)
    {
        foreach (var change in Of(migration))
        {
            builder.Sql(Update(change, from: change.New, to: change.Old));
        }
    }

    private static IReadOnlyList<TemplateTextChange> Of(Migration migration) =>
        ByMigration.TryGetValue(migration.GetType(), out var changes)
            ? changes
            : throw new InvalidOperationException($"{migration.GetType().Name} is not listed in {nameof(TemplateTextChanges)}.{nameof(ByMigration)}.");

    private static string Update(TemplateTextChange change, string from, string to) => $"""
        UPDATE message_templates SET text = {Literal(to)}
        WHERE cook_id IS NULL AND key = {Literal(change.Key)} AND lang = {Literal(SnakeCaseEnum.ToSnakeCase(change.Lang.ToString()))}
            AND text = {Literal(from)};
        """;

    private static string Literal(string text) => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
}
