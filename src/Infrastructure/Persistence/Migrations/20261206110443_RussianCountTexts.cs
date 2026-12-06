using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 15 review: Russian bot texts with a count read right for any number ("до бесплатной доставки ещё 1", "пробный
    /// период — 21 дн." instead of "ещё 1 заказ(а)", "21 дней"). Changes only rows that still have the old standard text;
    /// the list is in <see cref="TemplateTextChanges"/>. No schema change.
    /// </summary>
    public partial class RussianCountTexts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => TemplateTextChanges.Up(migrationBuilder, this);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => TemplateTextChanges.Down(migrationBuilder, this);
    }
}
