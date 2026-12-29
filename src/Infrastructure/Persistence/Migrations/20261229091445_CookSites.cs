using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CookSites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cook_site_old_slugs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    slug = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_site_old_slugs", x => x.id);
                    table.CheckConstraint("ck_cook_site_old_slugs_slug", "slug ~ '^[a-z][a-z0-9-]{1,28}[a-z0-9]$' AND slug NOT LIKE '%--%'");
                    table.ForeignKey(
                        name: "fk_cook_site_old_slugs_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cook_sites",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    slug = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    about = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    instagram = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    accent = table.Column<string>(type: "text", nullable: false),
                    slug_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_sites", x => x.id);
                    table.CheckConstraint("ck_cook_sites_accent", "accent IN ('berry', 'orange', 'green', 'teal', 'blue', 'plum')");
                    table.CheckConstraint("ck_cook_sites_instagram", "instagram ~ '^[a-z0-9._]{1,30}$'");
                    table.CheckConstraint("ck_cook_sites_slug", "slug ~ '^[a-z][a-z0-9-]{1,28}[a-z0-9]$' AND slug NOT LIKE '%--%'");
                    table.ForeignKey(
                        name: "fk_cook_sites_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cook_site_old_slugs_cook_id",
                table: "cook_site_old_slugs",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_cook_site_old_slugs_slug",
                table: "cook_site_old_slugs",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_sites_cook_id",
                table: "cook_sites",
                column: "cook_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_sites_slug",
                table: "cook_sites",
                column: "slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cook_site_old_slugs");

            migrationBuilder.DropTable(
                name: "cook_sites");
        }
    }
}
