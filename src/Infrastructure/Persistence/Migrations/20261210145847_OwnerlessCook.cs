using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cook handover PR1 (docs/superpowers/specs/2026-12-10-cook-handover.md): <c>cooks.owner_user_id</c> may be null,
    /// for a cook the platform owner made in the admin panel and has not handed over yet. The foreign key to
    /// <c>users</c> and its index stay. Down refuses while such a cook exists (there is no owner to put back).
    /// </summary>
    public partial class OwnerlessCook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "owner_user_id",
                table: "cooks",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM cooks WHERE owner_user_id IS NULL) THEN
                        RAISE EXCEPTION 'OwnerlessCook Down: cooks without an owner exist; hand them over first';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<long>(
                name: "owner_user_id",
                table: "cooks",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
