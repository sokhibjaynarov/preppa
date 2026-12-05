using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Step 15 (D1): the delivery list labels entrance, floor and apartment like the Mini App: "kirish {value}",
    /// "xonadon {value}" (uz) and "{value} этаж" (ru), given only to a bare number (<c>AddressDetailFormat</c>). Changes
    /// only rows that still have the old standard text; the list is in <see cref="TemplateTextChanges"/>. No schema change.
    /// </summary>
    public partial class AddressDetailTexts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => TemplateTextChanges.Up(migrationBuilder, this);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => TemplateTextChanges.Down(migrationBuilder, this);
    }
}
