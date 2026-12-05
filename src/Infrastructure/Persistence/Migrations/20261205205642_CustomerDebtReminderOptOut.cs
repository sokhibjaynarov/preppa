using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 15 (D4): a customer turns the cook's weekly debt reminder off in the Mini App profile. Adds
    /// <c>cook_customers.debt_reminders_enabled</c> (on for every existing customer; not the deadline reminder,
    /// <c>reminders_enabled</c>) and the line saying where to turn it off to the standard <c>bot.debt_reminder</c>, only on
    /// rows that still have the old standard text (the list is in <see cref="TemplateTextChanges"/>).
    /// <c>v_cook_daily_stats</c> does not read <c>cook_customers</c>.
    /// </summary>
    public partial class CustomerDebtReminderOptOut : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "debt_reminders_enabled",
                table: "cook_customers",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            TemplateTextChanges.Up(migrationBuilder, this);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            TemplateTextChanges.Down(migrationBuilder, this);

            migrationBuilder.DropColumn(
                name: "debt_reminders_enabled",
                table: "cook_customers");
        }
    }
}
