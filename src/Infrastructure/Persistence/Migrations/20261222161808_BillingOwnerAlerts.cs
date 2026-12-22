using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Owner alerts of billing: invoices the nightly job could not create, a cook marked "churned" that publishes menus
    /// again (nothing bills it), and the reason "a test payment" for WLCM money that did not go on its invoice. No schema change.
    /// </summary>
    public partial class BillingOwnerAlerts : Migration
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
                    { "owner.churned_cook_active", "uz", "{cook} \"ketgan\" holatida, lekin menyu e'lon qildi. Bu holatda unga hisob-faktura chiqmaydi: qaytgan bo'lsa, oshpaz kartasida holatini \"Faol\" qiling." },
                    { "owner.churned_cook_active", "ru", "{cook} в статусе «Ушёл», но опубликовал(а) меню. В этом статусе счета не выставляются: если повар вернулся, смените статус на «Активен» в карточке повара." },
                    { "owner.churned_cook_active", "en", "{cook} is \"Churned\" but published a menu. No invoice is issued in this status: if the cook is back, set the status to \"Active\" on the cook's page." },
                    { "owner.invoice_failed", "uz", "{month}: xato tufayli hisob-faktura yaratilmadi: {cooks}. Ertaga yana uriniladi. Admin panel → Monitoring → generate-invoices." },
                    { "owner.invoice_failed", "ru", "{month}: из-за ошибки счёт не создан: {cooks}. Завтра будет новая попытка. Админ-панель → Мониторинг → generate-invoices." },
                    { "owner.invoice_failed", "en", "{month}: no invoice was created because of an error: {cooks}. The next attempt is tomorrow. Admin panel → Monitoring → generate-invoices." },
                    { "owner.wlcm_reason.sandbox", "uz", "bu sinov to'lovi (WLCM sandbox), haqiqiy pul emas" },
                    { "owner.wlcm_reason.sandbox", "ru", "это тестовый платёж (WLCM sandbox), не настоящие деньги" },
                    { "owner.wlcm_reason.sandbox", "en", "this is a test payment (WLCM sandbox), not real money" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('owner.churned_cook_active', 'owner.invoice_failed', 'owner.wlcm_reason.sandbox');");
        }
    }
}
