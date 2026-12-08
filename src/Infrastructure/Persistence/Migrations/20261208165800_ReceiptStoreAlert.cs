using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The owners' alert when the private receipts bucket fails its check (<c>ReceiptStoreCheckJob</c>, every 10 minutes):
    /// a token without the receipts bucket (2026-12-08: 403 AccessDenied) is no longer found by the first customer.
    /// </summary>
    public partial class ReceiptStoreAlert : Migration
    {
        private static readonly string[] Text =
        [
            "owner.receipts_unavailable",
            "To'lov cheklari saqlagichi (R2) ishlamayapti: {problem}. Mijozlar chek yubora olmaydi yoki oshpaz uni ocha olmaydi. R2 tokenining cheklar bucket'iga ruxsatini va R2_RECEIPTS_BUCKET ni tekshiring.",
            "Хранилище чеков оплаты (R2) не работает: {problem}. Клиенты не могут отправить чек, или повар не может его открыть. Проверьте доступ токена R2 к бакету чеков и R2_RECEIPTS_BUCKET.",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,] { { Text[0], "uz", Text[1] }, { Text[0], "ru", Text[2] } });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{Text[0]}';");
        }
    }
}
