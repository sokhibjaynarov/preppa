using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// English, the third language (step 18, owner 2026-12-08): <c>users.language</c>, <c>tg_groups.language</c> and
    /// <c>message_templates.lang</c> accept <c>en</c>; every shared bot template gets its English row (<see cref="EnglishTexts"/>,
    /// money as "72,000 UZS"); the language picker gets a third button (<c>language.button_en</c>, "English" in every
    /// language) and its question names English too (<see cref="TemplateTextChanges"/>: an owner's edit stays). A Telegram
    /// <c>en</c> still maps to Uzbek: English is only picked. <c>Down</c> removes every <c>en</c> row and moves English users
    /// and groups back to Uzbek.
    /// </summary>
    public partial class English : Migration
    {
        /// <summary>The English text of every shared template at this migration: key, text.</summary>
        internal static readonly string[][] EnglishTexts =
        [
            ["bot.cook_panel_button", "Cook panel"],
            ["bot.cook_past_due", "Oshpazim: {amount} UZS for {period} is still unpaid, so your account is now \"payment overdue\". You can keep working.{card}"],
            ["bot.cook_welcome", "Hello, {name}! This is your bot. The order deadline summary, orders and reminders will now come here.\n/today — today's status\n/summary — summary"],
            ["bot.deadline_reminder", "{cook}: orders close at {time}, 15 minutes left."],
            ["bot.description", "{name} — home-cooked food. See today's menu and order delivery to your address."],
            ["bot.help", "The menu and orders open with the button. /menu — today's menu, /orders — my orders. Support: {support}"],
            ["bot.invoice.breakdown", "Monthly fee: {monthly} UZS\nOrders: {orders} × {per_order} UZS"],
            ["bot.invoice.card", "\n\nCard for payment: {card}"],
            ["bot.invoice.no_card", "\n\nFor payment details: {support}"],
            ["bot.invoice_issued", "Oshpazim: invoice for {period}.\n{breakdown}\nTotal: {amount} UZS.\nDue date: {due}.{card}"],
            ["bot.invoice_overdue", "Oshpazim: the payment of {amount} UZS for {period} was due on {due}. Please pay it.{card}"],
            ["bot.invoice_paid", "Oshpazim: your payment of {amount} UZS for {period} has been received. Thank you!"],
            ["bot.invoice_reminder", "Oshpazim: reminder. A payment of {amount} UZS for {period} is pending. Due date: {due}.{card}"],
            ["bot.language_prompt", "Tilni tanlang / Выберите язык / Choose a language"],
            ["bot.language_saved", "Language: English. Messages will now come in English."],
            ["bot.location_received", "Location received."],
            ["bot.location_request", "Send your location for the address: tap the button below."],
            ["bot.location_request.button", "Send location"],
            ["bot.location_return", "Go back to the Mini App and save the address."],
            ["bot.location_return.button", "Back to the Mini App"],
            ["bot.menu_button", "Menu"],
            ["bot.open_menu_button", "Open menu"],
            ["bot.order_accepted", "Your order has been accepted: {items}. Total: {total} UZS. Address: {address}. You can change or cancel it in the Mini App until the order deadline."],
            ["bot.order_cancelled_by_cook", "{cook} cancelled your order for {date}: {items}."],
            ["bot.order_delivered", "{cook}: your order has been delivered. Enjoy your meal!"],
            ["bot.order_edited_after_close", "{cook} changed your order for {date}: {items}. Amount: {old} UZS → {new} UZS."],
            ["bot.order_on_the_way", "{cook}: your order is on the way."],
            ["bot.order_refunded", "\n{amount} UZS will be returned to you."],
            ["bot.orders", "Tap the button to see your orders."],
            ["bot.orders_button", "My orders"],
            ["bot.receipt_confirmed", "{cook}: your payment has been accepted: {amount} UZS. Thank you!"],
            ["bot.receipt_reason", "\nReason: {reason}"],
            ["bot.receipt_rejected", "{cook} did not accept your receipt. Send the correct receipt again in the Mini App."],
            ["bot.short_description", "{name}: today's menu and ordering"],
            ["bot.start", "Hello! Welcome to the {name} bot. Tap the button to open today's menu."],
            ["bot.trial_ending", "Oshpazim: your trial ends on {date}. After that the monthly fee starts."],
            ["cmd.help", "Help"],
            ["cmd.language", "Change language"],
            ["cmd.menu", "Today's menu"],
            ["cmd.orders", "My orders"],
            ["cmd.start", "Start"],
            ["cmd.summary", "Current summary"],
            ["cmd.today", "Today's status"],
            ["cook.bot_removed", "Your bot was removed from the \"{group}\" group. The menu will no longer be posted there."],
            ["cook.deadline_soon", "Orders close at {time}, 30 minutes left. Orders so far: {orders}, total {total} UZS."],
            ["cook.group_linked", "Your bot is now linked to the \"{group}\" group."],
            ["cook.hint.broken", "Your bot @{username} is not working right now, so this message came here. Help: {support}"],
            ["cook.hint.button", "Open the bot"],
            ["cook.hint.start", "Messages now come from your bot @{username}. Open the bot and tap Start."],
            ["cook.late_order", "Extra order ({date}): {name}, {address}: {items}. Total {total} UZS.\nKitchen total now:\n{kitchen}"],
            ["cook.menu_not_published", "The menu for {date} was not published: when its publishing time came, the order deadline ({deadline}) had already passed. The menu went back to drafts."],
            ["cook.menu_not_published_suspended", "The menu for {date} was not published: your account is suspended. Questions: /help"],
            ["cook.menu_post_failed.attempts", "The menu post did not go out in the \"{group}\" group: Telegram did not respond 5 times. Tap \"Send again\" in the panel."],
            ["cook.menu_post_failed.deadline", "The menu post did not go out in the \"{group}\" group: the order deadline had already passed."],
            ["cook.menu_post_failed.forbidden", "The menu post did not go out in the \"{group}\" group: the bot is not in the group or may not write there. Fix it and tap \"Send again\" in the panel."],
            ["cook.menu_post_failed.not_found", "The menu post did not go out in the \"{group}\" group: Telegram could not find the group ({code}). Tap \"Send again\" in the panel."],
            ["cook.menu_post_failed.technical", "The menu post did not go out in the \"{group}\" group: a technical error, we are looking into it."],
            ["cook.menu_post_failed.upgraded", "The menu post did not go out in the \"{group}\" group: the group became a supergroup. Add the bot again through the group link."],
            ["cook.new_order", "New order: {name}, {address}: {items}. Total {total} UZS."],
            ["cook.no_menu_today", "No menu today."],
            ["cook.receipt_uploaded", "{name}: a payment receipt arrived for order #{order}: {amount} UZS. Mini App → Orders."],
            ["cook.summary.address", "Address: {address}"],
            ["cook.summary.alone", "alone: {qty}"],
            ["cook.summary.apartment", "apt {value}"],
            ["cook.summary.cash", "Cash to collect: {amount} UZS"],
            ["cook.summary.comment", "comment: {comment}"],
            ["cook.summary.contact", "Contact: {contact}"],
            ["cook.summary.customer", "Customer: {contact}"],
            ["cook.summary.delivery", "Delivery list:"],
            ["cook.summary.empty", "No orders."],
            ["cook.summary.entrance", "entrance {value}"],
            ["cook.summary.floor", "floor {value}"],
            ["cook.summary.gift", "gift: {gift}"],
            ["cook.summary.kitchen", "Kitchen list:"],
            ["cook.summary.kitchen_total", "Total to cook:"],
            ["cook.summary.landmark", "landmark: {value}"],
            ["cook.summary.packing", "Packing list:"],
            ["cook.summary.set_line", "contents: {items}"],
            ["cook.summary.sets", "Sets sold:"],
            ["cook.summary.stop", "{address} — orders: {orders}"],
            ["cook.summary.title", "{date}: order deadline summary"],
            ["cook.summary.title_current", "{date}: current status (orders still open)"],
            ["cook.summary.totals", "Orders: {orders}, total {total} UZS"],
            ["cook.today", "{date}: {state}. Orders: {orders}, total {total} UZS."],
            ["cook.today.state.closed", "orders closed"],
            ["cook.today.state.delivered", "delivered"],
            ["cook.today.state.draft", "menu is a draft"],
            ["cook.today.state.open", "orders open until {time}"],
            ["cook.today.state.scheduled", "menu will be published at {time}"],
            ["language.button_en", "English"],
            ["language.button_ru", "Русский"],
            ["language.button_uz", "O'zbekcha"],
            ["menu_post.bonus.discount", "{address}: {count}/{threshold} — {left} more for a {percent}% discount"],
            ["menu_post.bonus.discount.reached", "{address}: {count}/{threshold} — {percent}% discount ✅"],
            ["menu_post.bonus.free_delivery", "{address}: {count}/{threshold} — {left} more for free delivery"],
            ["menu_post.bonus.free_delivery.reached", "{address}: {count}/{threshold} — free delivery ✅"],
            ["menu_post.bonus.gift", "{address}: {count}/{threshold} — {left} more for {gift} for everyone"],
            ["menu_post.bonus.gift.reached", "{address}: {count}/{threshold} — {gift} for everyone ✅"],
            ["menu_post.button", "Order"],
            ["menu_post.closed", "Orders closed."],
            ["menu_post.deadline", "Order by {time}"],
            ["menu_post.delivery", "Delivery: {from}–{to}"],
            ["menu_post.dish", "• {name} — {price} UZS"],
            ["menu_post.dishes_header", "Separate dishes:"],
            ["menu_post.left", " ({count} left)"],
            ["menu_post.set_items", "↳ {items}"],
            ["menu_post.sets_header", "Sets:"],
            ["menu_post.sold_out", " — sold out"],
            ["menu_post.title", "🍽 Menu for {date}"],
            ["owner.bot_removed", "{cook}: the bot was removed from the \"{group}\" group."],
            ["owner.cook.card", "{cook} — {status}\nPhone: {phone}\nDistrict: {district}\nPlan: {plan} | Trial ends: {trial}\nOrders (7 days): {orders} | Active days in a row: {streak}\nLast activity: {last}"],
            ["owner.cook.many", "Cooks found: {count}, be more specific:\n{list}"],
            ["owner.cook.not_found", "Not found: {query}"],
            ["owner.cook.usage", "Type: /cook <name or phone>"],
            ["owner.cook_churned", "{cook} has not been active for 30 days: status \"churned\"."],
            ["owner.cook_past_due", "{cook} is now \"payment overdue\": {amount} UZS for {period}."],
            ["owner.cooks_without_plan", "{period}: no invoice was issued to cooks without a plan: {cooks}"],
            ["owner.errors.item", "{time} {bot}: {method} {code} {description}"],
            ["owner.errors.none", "No errors."],
            ["owner.errors.title", "Latest errors:"],
            ["owner.invoice_overdue", "{cook}: the payment of {amount} UZS for {period} was due on {due}."],
            ["owner.invoice_undelivered", "The invoice for {period} did not reach {cook}: {error}"],
            ["owner.menu_close_failed", "{cook}: the menu for {date} failed to close {failures} times in a row. Last error: {error}"],
            ["owner.menu_post_failed", "{cook}: the menu post did not go out in the \"{group}\" group, request error: {error}"],
            ["owner.new_cook", "A new cook has registered: {name} (source: {source}). To create their bot yourself, tap the button."],
            ["owner.payment_details_missing", "Payment details are not set: invoices were sent without a card (Billing → Payment details)."],
            ["owner.platform_bot", "platform bot"],
            ["owner.receipts_unavailable", "The payment receipt store (R2) is not working: {problem}. Customers cannot send a receipt, or the cook cannot open it. Check the R2 token's access to the receipts bucket and R2_RECEIPTS_BUCKET."],
            ["owner.report.cook", "{mark}  {cook}: orders {orders}{addresses}"],
            ["owner.report.day_off", ", day off"],
            ["owner.report.errors", "Errors: {errors} (bot removed from a group: {removed})"],
            ["owner.report.no_cooks", "No cooks."],
            ["owner.report.no_menu_days", ", work days without a menu: {days}"],
            ["owner.report.personal", "personal {count}"],
            ["owner.report.title", "Today, {date}"],
            ["owner.report.totals", "Active cooks: {active}/{cooks} | Orders: {orders} | GMV: {gmv} UZS"],
            ["owner.report.trial_item", "{cook} ({days} d)"],
            ["owner.report.trials", "Trial ending: {list}"],
            ["owner.stats", "Today, {date}: active cooks {active}/{cooks}, orders {orders}, GMV {gmv} UZS\n7 days: active this week {weekly}/{cooks}, orders {orders7}, GMV {gmv7} UZS\nOn trial: {trials} | MRR: {mrr} UZS"],
            ["owner.status.active", "active"],
            ["owner.status.churned", "churned"],
            ["owner.status.past_due", "payment overdue"],
            ["owner.status.suspended", "suspended"],
            ["owner.status.trial", "on trial"],
            ["owner.summary_failed", "{cook}: the order deadline summary for {date} was not delivered to the cook ({error})."],
            ["owner.token_revoked", "{cook}: the token of the bot @{username} does not work. The bot has stopped."],
            ["owner.trial_ended", "{cook}: the trial ended on {date}."],
            ["owner.trials.item", "{cook}: {days} d left (until {date})"],
            ["owner.trials.item_open", "{cook}: no end date set"],
            ["owner.trials.item_over", "{cook}: trial ended on {date}"],
            ["owner.trials.none", "No cooks on trial."],
            ["owner.trials.title", "Cooks on trial:"],
            ["owner.unmatched_bot", "The bot @{username} was created (creator's Telegram ID: {creator}), but no request was waiting for it: not linked."],
            ["owner.webhook_unhealthy", "Problem with the {bot} webhook: pending updates: {pending}, last error: {error}"],
            ["platform.add_to_group_button", "Add to group"],
            ["platform.admin_added", "You have been added to the admin panel as support."],
            ["platform.ask_district", "Which district are you in? Type it."],
            ["platform.ask_name", "Type your name or your kitchen's name. It will be your bot's name (up to 64 characters)."],
            ["platform.ask_phone", "Send your phone number with the button below."],
            ["platform.ask_photo", "Send a photo of your kitchen or of yourself. It will be your bot's photo."],
            ["platform.bot_pending", "You are registered, but your bot has not been created yet. Tap the button and confirm in Telegram."],
            ["platform.bot_ready", "Your bot is ready: @{username}. First open it and tap Start: the summary, orders and reminders will come to this bot. Then add it to your customers' group: the menu will be posted there."],
            ["platform.create_bot_button", "Create my bot"],
            ["platform.district_invalid", "The district name must be 1 to 64 characters."],
            ["platform.help", "Oshpazim: an ordering platform for home cooks. /start — registration and your bot's status. Support: {support}"],
            ["platform.invite_invalid", "The invite link is invalid, already used or expired."],
            ["platform.language_prompt", "Tilni tanlang / Выберите язык / Choose a language"],
            ["platform.language_saved", "Language: English. Messages will now come in English."],
            ["platform.name_invalid", "The name must be 1 to 64 characters. Type it again."],
            ["platform.phone_button", "Send my phone"],
            ["platform.phone_invalid", "Send only your own number with the button below."],
            ["platform.photo_invalid", "Please send a photo."],
            ["platform.register_button", "I'm a cook"],
            ["platform.registered", "Congratulations, {name}! You are registered, with a {trial_days}-day trial. Now create your bot: tap the button and confirm in Telegram."],
            ["platform.today_moved", "This is now in your bot: @{username}. Open it and send {command}."],
            ["platform.welcome", "Hello! This is Oshpazim — an ordering platform for home cooks. Once you register, you get your own bot: the menu is posted to your customers' group, and orders, bonuses and payments are counted automatically."],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_language",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_message_templates_lang",
                table: "message_templates");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_language",
                table: "users",
                sql: "language IN ('uz', 'ru', 'en')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups",
                sql: "language IN ('uz', 'ru', 'en')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_message_templates_lang",
                table: "message_templates",
                sql: "lang IN ('uz', 'ru', 'en')");

            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,] { { "language.button_en", "uz", "English" }, { "language.button_en", "ru", "English" } });
            foreach (var text in EnglishTexts)
            {
                migrationBuilder.InsertData(
                    table: "message_templates",
                    columns: ["key", "lang", "text"],
                    columnTypes: ["text", "text", "text"],
                    values: new object[] { text[0], "en", text[1] });
            }

            TemplateTextChanges.Up(migrationBuilder, this);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            TemplateTextChanges.Down(migrationBuilder, this);
            migrationBuilder.Sql("DELETE FROM message_templates WHERE lang = 'en' OR key = 'language.button_en';");
            migrationBuilder.Sql("UPDATE users SET language = 'uz' WHERE language = 'en';");
            migrationBuilder.Sql("UPDATE tg_groups SET language = 'uz' WHERE language = 'en';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_language",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_message_templates_lang",
                table: "message_templates");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_language",
                table: "users",
                sql: "language IN ('uz', 'ru')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups",
                sql: "language IN ('uz', 'ru')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_message_templates_lang",
                table: "message_templates",
                sql: "lang IN ('uz', 'ru')");
        }
    }
}
