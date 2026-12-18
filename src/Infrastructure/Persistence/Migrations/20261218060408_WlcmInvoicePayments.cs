using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 19c: a cook pays the invoice through a payment app (WLCM). The WLCM orders of an invoice, the app names as
    /// invoice payment methods (customer payments keep cash and card) and the texts of the app buttons and owner alerts.
    /// </summary>
    public partial class WlcmInvoicePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_method",
                table: "invoices");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_invoices_id_cook_id",
                table: "invoices",
                columns: new[] { "id", "cook_id" });

            migrationBuilder.CreateTable(
                name: "invoice_payment_orders",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    invoice_id = table.Column<long>(type: "bigint", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    external_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    wlcm_order_id = table.Column<long>(type: "bigint", nullable: true),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    last_provider = table.Column<string>(type: "text", nullable: true),
                    provider = table.Column<string>(type: "text", nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_payment_orders", x => x.id);
                    table.CheckConstraint("ck_invoice_payment_orders_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_invoice_payment_orders_attempt_non_negative", "attempt >= 0");
                    table.CheckConstraint("ck_invoice_payment_orders_last_provider", "last_provider IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");
                    table.CheckConstraint("ck_invoice_payment_orders_provider", "provider IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");
                    table.CheckConstraint("ck_invoice_payment_orders_status", "status IN ('creating', 'open', 'paid', 'unapplied', 'cancelled', 'failed', 'unknown')");
                    table.ForeignKey(
                        name: "fk_invoice_payment_orders_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_payment_orders_invoices_invoice_id_cook_id",
                        columns: x => new { x.invoice_id, x.cook_id },
                        principalTable: "invoices",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_method",
                table: "invoices",
                sql: "method IN ('cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr')");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_cook_id",
                table: "invoice_payment_orders",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_external_id",
                table: "invoice_payment_orders",
                column: "external_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_invoice_id_cook_id",
                table: "invoice_payment_orders",
                columns: new[] { "invoice_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payment_orders_wlcm_order_id",
                table: "invoice_payment_orders",
                column: "wlcm_order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_invoice_payment_orders_live",
                table: "invoice_payment_orders",
                column: "invoice_id",
                unique: true,
                filter: "status IN ('creating', 'open')");
            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { "bot.invoice.apps", "uz", "\n\nYoki pastdagi ilovalardan biri orqali to'lang: to'lov o'zi qabul qilinadi." },
                    { "bot.invoice.apps", "ru", "\n\nИли оплатите через одно из приложений ниже: оплата зачтётся автоматически." },
                    { "bot.invoice.apps", "en", "\n\nOr pay with one of the apps below: the payment is recorded automatically." },
                    { "owner.wlcm_method.card", "uz", "karta" },
                    { "owner.wlcm_method.card", "ru", "карта" },
                    { "owner.wlcm_method.card", "en", "card" },
                    { "owner.wlcm_method.cash", "uz", "naqd" },
                    { "owner.wlcm_method.cash", "ru", "наличные" },
                    { "owner.wlcm_method.cash", "en", "cash" },
                    { "owner.wlcm_orphan", "uz", "WLCM'da Preppa buyurtmasiga {amount} so'm to'lov keldi, lekin u bazada topilmadi (buyurtma {order}). WLCM kabinetida tekshiring." },
                    { "owner.wlcm_orphan", "ru", "В WLCM пришла оплата {amount} сум по заказу Preppa, но его нет в базе (заказ {order}). Проверьте в кабинете WLCM." },
                    { "owner.wlcm_orphan", "en", "WLCM received a {amount} UZS payment for a Preppa order that is not in the database (order {order}). Check the WLCM dashboard." },
                    { "owner.wlcm_payment_unapplied", "uz", "{cook}: {provider} orqali {amount} so'm keldi, lekin {period} hisob-fakturasiga yozilmadi: {reason}. Billing'da tekshiring; pul ortiqcha bo'lsa, WLCM kabinetidan qaytaring." },
                    { "owner.wlcm_payment_unapplied", "ru", "{cook}: через {provider} пришло {amount} сум, но оплата не зачтена в счёт за {period}: {reason}. Проверьте в разделе «Биллинг»; если оплата лишняя, верните её в кабинете WLCM." },
                    { "owner.wlcm_payment_unapplied", "en", "{cook}: {amount} UZS arrived through {provider}, but it was not applied to the invoice for {period}: {reason}. Check Billing; if the payment is extra, refund it in the WLCM dashboard." },
                    { "owner.wlcm_reason.amount_mismatch", "uz", "summa {expected} so'm bo'lishi kerak edi" },
                    { "owner.wlcm_reason.amount_mismatch", "ru", "сумма должна быть {expected} сум" },
                    { "owner.wlcm_reason.amount_mismatch", "en", "the amount should be {expected} UZS" },
                    { "owner.wlcm_reason.invoice_cancelled", "uz", "hisob-faktura bekor qilingan" },
                    { "owner.wlcm_reason.invoice_cancelled", "ru", "счёт отменён" },
                    { "owner.wlcm_reason.invoice_cancelled", "en", "the invoice is cancelled" },
                    { "owner.wlcm_reason.invoice_paid", "uz", "hisob-faktura {date} da qo'lda to'langan deb belgilangan ({method})" },
                    { "owner.wlcm_reason.invoice_paid", "ru", "счёт {date} отмечен оплаченным вручную ({method})" },
                    { "owner.wlcm_reason.invoice_paid", "en", "the invoice was marked paid by hand on {date} ({method})" },
                    { "owner.wlcm_reason.invoice_paid_online", "uz", "hisob-faktura {date} da {method} orqali allaqachon to'langan" },
                    { "owner.wlcm_reason.invoice_paid_online", "ru", "счёт уже оплачен {date} через {method}" },
                    { "owner.wlcm_reason.invoice_paid_online", "en", "the invoice was already paid through {method} on {date}" },
                    { "owner.wlcm_reason.second_payment", "uz", "bu buyurtma allaqachon to'langan, bu ikkinchi to'lov" },
                    { "owner.wlcm_reason.second_payment", "ru", "этот заказ уже оплачен, это второй платёж" },
                    { "owner.wlcm_reason.second_payment", "en", "this order was already paid; this is a second payment" },
                    { "owner.wlcm_refunded", "uz", "{cook}: {period} hisob-fakturasi uchun {provider} orqali kelgan {amount} so'm WLCM'da qaytarildi. Hisob-faktura to'langan holicha qoldi; kerak bo'lsa, Billing'da tekshiring." },
                    { "owner.wlcm_refunded", "ru", "{cook}: оплата {amount} сум через {provider} за {period} возвращена в WLCM. Счёт остался оплаченным; при необходимости проверьте в разделе «Биллинг»." },
                    { "owner.wlcm_refunded", "en", "{cook}: the {amount} UZS payment through {provider} for {period} was refunded in WLCM. The invoice is still marked paid; check Billing if needed." },
                    { "owner.wlcm_unavailable", "uz", "WLCM bilan ishlab bo'lmayapti: {problem}. Ilova orqali to'lovlar yozilmayapti; kalitlarni va server IP'sini tekshiring." },
                    { "owner.wlcm_unavailable", "ru", "Не удаётся работать с WLCM: {problem}. Оплаты через приложения не зачитываются; проверьте ключи и IP сервера." },
                    { "owner.wlcm_unavailable", "en", "WLCM is not reachable: {problem}. App payments are not being recorded; check the keys and the server IP." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key IN ('bot.invoice.apps', 'owner.wlcm_orphan', 'owner.wlcm_payment_unapplied', 'owner.wlcm_reason.amount_mismatch', 'owner.wlcm_reason.invoice_cancelled', 'owner.wlcm_reason.invoice_paid', 'owner.wlcm_reason.invoice_paid_online', 'owner.wlcm_method.cash', 'owner.wlcm_method.card', 'owner.wlcm_reason.second_payment', 'owner.wlcm_refunded', 'owner.wlcm_unavailable');");

            migrationBuilder.DropTable(
                name: "invoice_payment_orders");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_invoices_id_cook_id",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_method",
                table: "invoices");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_method",
                table: "invoices",
                sql: "method IN ('cash', 'card', 'click', 'payme')");
        }
    }
}
