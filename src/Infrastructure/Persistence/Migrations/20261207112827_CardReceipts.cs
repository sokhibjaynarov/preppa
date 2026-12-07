using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 16 (card receipts): <c>payment_receipts</c>, <c>receipt_deletions</c>, the analytics event types
    /// <c>receipt_uploaded</c>, <c>receipt_confirmed</c>, <c>receipt_rejected</c> (the check only widens), and the messages
    /// (uz, ru): the cook hears of a new receipt from the platform bot, the customer of the decision from the cook's bot.
    /// </summary>
    public partial class CardReceipts : Migration
    {
        private static readonly string[][] Texts =
        [
            ["cook.receipt_uploaded",
                "{name}: #{order} buyurtma uchun to'lov cheki keldi: {amount} so'm. Mini App → Buyurtmalar.",
                "{name}: пришёл чек оплаты за заказ #{order}: {amount} сум. Mini App → Заказы."],
            ["bot.receipt_confirmed",
                "{cook}: to'lovingiz qabul qilindi: {amount} so'm. Rahmat!",
                "{cook}: ваша оплата принята: {amount} сум. Спасибо!"],
            ["bot.receipt_rejected",
                "{cook} chekingizni qabul qilmadi. Mini App'da to'g'ri chekni qayta yuboring.",
                "{cook} не принял(а) ваш чек. Отправьте правильный чек ещё раз в Mini App."],
            ["bot.receipt_reason",
                "\nSabab: {reason}",
                "\nПричина: {reason}"],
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

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_type",
                table: "events");

            migrationBuilder.CreateTable(
                name: "payment_receipts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_customer_id = table.Column<long>(type: "bigint", nullable: false),
                    order_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    amount_at_upload = table.Column<long>(type: "bigint", nullable: false),
                    confirmed_amount = table.Column<long>(type: "bigint", nullable: true),
                    card_last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    card_holder = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reject_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    object_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    key_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    client_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by = table.Column<long>(type: "bigint", nullable: false),
                    decided_by = table.Column<long>(type: "bigint", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_receipts", x => x.id);
                    table.CheckConstraint("ck_payment_receipts_amounts_non_negative", "amount_at_upload >= 0 AND (confirmed_amount IS NULL OR confirmed_amount >= 0)");
                    table.CheckConstraint("ck_payment_receipts_confirmed_amount", "(status = 'confirmed') = (confirmed_amount IS NOT NULL)");
                    table.CheckConstraint("ck_payment_receipts_size_positive", "size_bytes > 0");
                    table.CheckConstraint("ck_payment_receipts_status", "status IN ('pending', 'confirmed', 'rejected')");
                    table.ForeignKey(
                        name: "fk_payment_receipts_cook_customers_cook_customer_id_cook_id",
                        columns: x => new { x.cook_customer_id, x.cook_id },
                        principalTable: "cook_customers",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_orders_order_id_cook_id",
                        columns: x => new { x.order_id, x.cook_id },
                        principalTable: "orders",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_payments_payment_id_cook_id",
                        columns: x => new { x.payment_id, x.cook_id },
                        principalTable: "payments",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_users_decided_by",
                        column: x => x.decided_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_receipts_users_uploaded_by",
                        column: x => x.uploaded_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "receipt_deletions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    object_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receipt_deletions", x => x.id);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_type",
                table: "events",
                sql: "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked', 'receipt_uploaded', 'receipt_confirmed', 'receipt_rejected')");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_cook_customer_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "cook_customer_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_cook_id_client_request_id",
                table: "payment_receipts",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_created_at",
                table: "payment_receipts",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_decided_by",
                table: "payment_receipts",
                column: "decided_by");

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_object_key",
                table: "payment_receipts",
                column: "object_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_order_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "order_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_payment_id_cook_id",
                table: "payment_receipts",
                columns: new[] { "payment_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_uploaded_by",
                table: "payment_receipts",
                column: "uploaded_by");

            migrationBuilder.CreateIndex(
                name: "ux_payment_receipts_live_order",
                table: "payment_receipts",
                column: "order_id",
                unique: true,
                filter: "status IN ('pending', 'confirmed')");

            migrationBuilder.CreateIndex(
                name: "ix_receipt_deletions_next_attempt_at",
                table: "receipt_deletions",
                column: "next_attempt_at");

            migrationBuilder.CreateIndex(
                name: "ix_receipt_deletions_object_key",
                table: "receipt_deletions",
                column: "object_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var text in Texts)
            {
                migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{text[0]}';");
            }

            migrationBuilder.DropTable(
                name: "payment_receipts");

            migrationBuilder.DropTable(
                name: "receipt_deletions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_type",
                table: "events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_type",
                table: "events",
                sql: "type IN ('menu_published', 'order_created', 'order_cancelled', 'menu_closed', 'summary_sent', 'payment_marked', 'cook_registered', 'group_linked', 'group_unlinked')");
        }
    }
}
