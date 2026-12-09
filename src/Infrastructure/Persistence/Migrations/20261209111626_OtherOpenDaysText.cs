using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Future menus: the cook's <c>/today</c> and <c>/summary</c> also list the other days still taking orders (a later
    /// day's published menu, an earlier one whose deadline was extended past midnight), under this heading.
    /// </summary>
    public partial class OtherOpenDaysText : Migration
    {
        private const string Key = "cook.other_open_days";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "message_templates",
                columns: ["key", "lang", "text"],
                columnTypes: ["text", "text", "text"],
                values: new object[,]
                {
                    { Key, "uz", "Qabul ochiq boshqa kunlar:" },
                    { Key, "ru", "Другие дни с открытым приёмом:" },
                    { Key, "en", "Other days taking orders:" },
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DELETE FROM message_templates WHERE cook_id IS NULL AND key = '{Key}';");
        }
    }
}
