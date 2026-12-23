using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Errors in people's browsers reach the server (SPEC "Brauzerdagi xatolar"): an owner alert when a screen did not
    /// open. No schema change.
    /// </summary>
    public partial class ClientErrorAlert : Migration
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
                    { "owner.client_error", "uz", "Ilovada xato: {app}, {kind}\n{message}\n\nrender — ekran ochilmadi; chunk — ilovaning bir qismi yuklanmadi (yangi versiyadan keyin odatiy hol: sahifa o'zi qayta yuklanadi). Batafsil server logida: \"Client error\". Bu ilova haqida keyingi xabar kamida 6 soatdan keyin." },
                    { "owner.client_error", "ru", "Ошибка в приложении: {app}, {kind}\n{message}\n\nrender — экран не открылся; chunk — часть приложения не загрузилась (после обновления это обычно: страница перезагрузится сама). Подробности в логе сервера: \"Client error\". Следующее сообщение об этом приложении не раньше чем через 6 часов." },
                    { "owner.client_error", "en", "App error: {app}, {kind}\n{message}\n\nrender: a screen did not open; chunk: a part of the app did not load (usual after a release: the page reloads itself). Details in the server log: \"Client error\". The next message about this app comes in 6 hours at the earliest." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM message_templates WHERE cook_id IS NULL AND key = 'owner.client_error';");
        }
    }
}
