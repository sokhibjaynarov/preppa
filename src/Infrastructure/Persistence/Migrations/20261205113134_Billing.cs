using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 11 (billing): an invoice keeps what its amount was made of (plan, prices, order count; 0 on older rows);
    /// paid means paid_at and method, unpaid means neither; plan names are unique ignoring case (an expression index,
    /// SQL); pending invoices are indexed by due time; the billing texts of the platform bot (uz, ru). Only adds.
    /// </summary>
    public partial class Billing : Migration
    {
        private static readonly string[][] Texts =
        [
            ["bot.invoice_issued",
                "Oshpazim: {period} uchun hisob-faktura.\n{breakdown}\nJami: {amount} so'm.\nTo'lov muddati: {due}.{card}",
                "Oshpazim: счёт за {period}.\n{breakdown}\nИтого: {amount} сум.\nСрок оплаты: {due}.{card}"],
            ["bot.invoice.breakdown",
                "Oylik to'lov: {monthly} so'm\nBuyurtmalar: {orders} × {per_order} so'm",
                "Ежемесячная плата: {monthly} сум\nЗаказы: {orders} × {per_order} сум"],
            ["bot.invoice.card", "\n\nTo'lov uchun karta: {card}", "\n\nКарта для оплаты: {card}"],
            ["bot.invoice.no_card", "\n\nTo'lov rekvizitlari uchun: {support}", "\n\nРеквизиты для оплаты: {support}"],
            ["bot.invoice_reminder",
                "Oshpazim: eslatma. {period} uchun {amount} so'm to'lov kutilmoqda. Muddat: {due}.{card}",
                "Oshpazim: напоминание. Ожидается оплата {amount} сум за {period}. Срок: {due}.{card}"],
            ["bot.invoice_paid",
                "Oshpazim: {period} uchun {amount} so'm to'lovingiz qabul qilindi. Rahmat!",
                "Oshpazim: ваша оплата {amount} сум за {period} получена. Спасибо!"],
            ["bot.invoice_overdue",
                "Oshpazim: {period} uchun {amount} so'm to'lov muddati ({due}) o'tdi. Iltimos, to'lovni amalga oshiring.{card}",
                "Oshpazim: срок оплаты {amount} сум за {period} ({due}) прошёл. Пожалуйста, оплатите.{card}"],
            ["bot.trial_ending",
                "Oshpazim: sinov davringiz {date} kuni tugaydi. Undan keyin oylik to'lov boshlanadi.",
                "Oshpazim: ваш пробный период заканчивается {date}. После него начнётся ежемесячная оплата."],
            ["bot.cook_past_due",
                "Oshpazim: {period} uchun {amount} so'm hali to'lanmagan, hisobingiz \"to'lov kechikkan\" holatiga o'tdi. Ishlashda davom etasiz.{card}",
                "Oshpazim: {amount} сум за {period} ещё не оплачены, ваш аккаунт переведён в статус «оплата просрочена». Вы продолжаете работать.{card}"],
            ["owner.invoice_overdue",
                "{cook}: {period} uchun {amount} so'm to'lov muddati ({due}) o'tdi.",
                "{cook}: срок оплаты {amount} сум за {period} ({due}) прошёл."],
            ["owner.cook_past_due",
                "{cook} \"to'lov kechikkan\" holatiga o'tdi: {period} uchun {amount} so'm.",
                "{cook} переведён(а) в статус «оплата просрочена»: {amount} сум за {period}."],
            ["owner.cook_churned",
                "{cook} 30 kundan beri faol emas: holati \"yopilgan\" (churned).",
                "{cook} не активен(на) 30 дней: статус «ушёл» (churned)."],
            ["owner.trial_ended",
                "{cook}: sinov davri {date} kuni tugadi.",
                "{cook}: пробный период закончился {date}."],
            ["owner.invoice_undelivered",
                "{cook}ga {period} hisob-fakturasi yetkazilmadi: {error}",
                "{cook}: счёт за {period} не доставлен: {error}"],
            ["owner.cooks_without_plan",
                "{period}: tarifi yo'q oshpazlarga hisob-faktura chiqmadi: {cooks}",
                "{period}: поварам без тарифа счёт не выставлен: {cooks}"],
            ["owner.payment_details_missing",
                "To'lov rekvizitlari kiritilmagan: hisob-fakturalar kartasiz yuborildi (Billing → To'lov rekvizitlari).",
                "Реквизиты для оплаты не заданы: счета отправлены без карты (Billing → Реквизиты)."],
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "monthly_price",
                table: "invoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "order_count",
                table: "invoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "per_order_price",
                table: "invoices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "plan_id",
                table: "invoices",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_plans_name_not_blank",
                table: "plans",
                sql: "btrim(name) <> ''");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_due_at",
                table: "invoices",
                column: "due_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_plan_id",
                table: "invoices",
                column: "plan_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_monthly_price_non_negative",
                table: "invoices",
                sql: "monthly_price >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_order_count_non_negative",
                table: "invoices",
                sql: "order_count >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_paid_consistent",
                table: "invoices",
                sql: "(status = 'paid') = (paid_at IS NOT NULL) AND (status = 'paid') = (method IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_per_order_price_non_negative",
                table: "invoices",
                sql: "per_order_price >= 0");

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_plans_plan_id",
                table: "invoices",
                column: "plan_id",
                principalTable: "plans",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("CREATE UNIQUE INDEX ix_plans_name_lower ON plans (lower(name));");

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

            migrationBuilder.Sql("DROP INDEX ix_plans_name_lower;");

            migrationBuilder.DropForeignKey(
                name: "fk_invoices_plans_plan_id",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_plans_name_not_blank",
                table: "plans");

            migrationBuilder.DropIndex(
                name: "ix_invoices_due_at",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_invoices_plan_id",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_monthly_price_non_negative",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_order_count_non_negative",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_paid_consistent",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_per_order_price_non_negative",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "monthly_price",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "order_count",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "per_order_price",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "plan_id",
                table: "invoices");
        }
    }
}
