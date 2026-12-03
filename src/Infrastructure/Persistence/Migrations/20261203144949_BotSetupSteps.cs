using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BotSetupSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // xmin is a PostgreSQL system column: the concurrency token needs no schema change.
            migrationBuilder.CreateTable(
                name: "cook_bot_setup_steps",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_bot_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cook_bot_setup_steps", x => x.id);
                    table.CheckConstraint("ck_cook_bot_setup_steps_kind", "kind IN ('webhook', 'name', 'description', 'short_description', 'photo', 'commands', 'menu_button', 'settings')");
                    table.ForeignKey(
                        name: "fk_cook_bot_setup_steps_cook_bots_cook_bot_id_cook_id",
                        columns: x => new { x.cook_bot_id, x.cook_id },
                        principalTable: "cook_bots",
                        principalColumns: new[] { "id", "cook_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cook_bot_setup_steps_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_bot_id_cook_id",
                table: "cook_bot_setup_steps",
                columns: new[] { "cook_bot_id", "cook_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_bot_id_kind",
                table: "cook_bot_setup_steps",
                columns: new[] { "cook_bot_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cook_bot_setup_steps_cook_id",
                table: "cook_bot_setup_steps",
                column: "cook_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cook_bot_setup_steps");

        }
    }
}
