using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MenuPostDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "language",
                table: "tg_groups",
                type: "text",
                nullable: false,
                defaultValue: "uz");

            // Existing groups post in their cook's language (SPEC "Menyu posti": the group's language, default the cook's).
            migrationBuilder.Sql("""
                UPDATE tg_groups AS g SET language = u.language
                FROM cooks AS c JOIN users AS u ON u.id = c.owner_user_id
                WHERE c.id = g.cook_id;
                """);

            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "menu_posts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "has_photo",
                table: "menu_posts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "last_text",
                table: "menu_posts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at",
                table: "menu_posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "group_offices",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    office_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_offices", x => x.id);
                    table.ForeignKey(
                        name: "fk_group_offices_offices_office_id_cook_id",
                        columns: x => new { x.office_id, x.cook_id },
                        principalTable: "offices",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_group_offices_tg_groups_group_id_cook_id",
                        columns: x => new { x.group_id, x.cook_id },
                        principalTable: "tg_groups",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups",
                sql: "language IN ('uz', 'ru')");

            migrationBuilder.CreateIndex(
                name: "ix_group_offices_group_id_cook_id",
                table: "group_offices",
                columns: new[] { "group_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_offices_group_id_office_id",
                table: "group_offices",
                columns: new[] { "group_id", "office_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_group_offices_office_id_cook_id",
                table: "group_offices",
                columns: new[] { "office_id", "cook_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "group_offices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tg_groups_language",
                table: "tg_groups");

            migrationBuilder.DropColumn(
                name: "language",
                table: "tg_groups");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "has_photo",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "last_text",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "menu_posts");
        }
    }
}
