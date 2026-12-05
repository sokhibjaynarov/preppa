using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdminPanel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "recipient_count",
                table: "broadcasts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "started_at",
                table: "broadcasts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "broadcasts",
                type: "text",
                nullable: false,
                defaultValueSql: "'draft'");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "tested_at",
                table: "broadcasts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tested_text_hash",
                table: "broadcasts",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "impersonation_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    admin_user_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    can_write = table.Column<bool>(type: "boolean", nullable: false),
                    code_hash = table.Column<string>(type: "text", nullable: false),
                    code_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    code_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_impersonation_sessions", x => x.id);
                    table.CheckConstraint("ck_impersonation_sessions_reason_length", "length(reason) BETWEEN 3 AND 500");
                    table.ForeignKey(
                        name: "fk_impersonation_sessions_admin_users_admin_user_id",
                        column: x => x.admin_user_id,
                        principalTable: "admin_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_impersonation_sessions_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "webhook_checks",
                columns: table => new
                {
                    bot_id = table.Column<long>(type: "bigint", nullable: false),
                    cook_id = table.Column<long>(type: "bigint", nullable: true),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    pending_update_count = table.Column<int>(type: "integer", nullable: false),
                    last_error_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error_message = table.Column<string>(type: "text", nullable: true),
                    url_matches = table.Column<bool>(type: "boolean", nullable: false),
                    check_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_checks", x => x.bot_id);
                    table.CheckConstraint("ck_webhook_checks_pending_non_negative", "pending_update_count >= 0");
                    table.ForeignKey(
                        name: "fk_webhook_checks_cooks_cook_id",
                        column: x => x.cook_id,
                        principalTable: "cooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_broadcasts_recipient_count_non_negative",
                table: "broadcasts",
                sql: "recipient_count >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_broadcasts_status",
                table: "broadcasts",
                sql: "status IN ('draft', 'sending', 'sent')");

            migrationBuilder.CreateIndex(
                name: "ix_bot_errors_created_at",
                table: "bot_errors",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_created_at",
                table: "audit_log",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_admin_user_id",
                table: "impersonation_sessions",
                column: "admin_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_code_hash",
                table: "impersonation_sessions",
                column: "code_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_impersonation_sessions_cook_id",
                table: "impersonation_sessions",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_webhook_checks_cook_id",
                table: "webhook_checks",
                column: "cook_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "impersonation_sessions");

            migrationBuilder.DropTable(
                name: "webhook_checks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_broadcasts_recipient_count_non_negative",
                table: "broadcasts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_broadcasts_status",
                table: "broadcasts");

            migrationBuilder.DropIndex(
                name: "ix_bot_errors_created_at",
                table: "bot_errors");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_created_at",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "recipient_count",
                table: "broadcasts");

            migrationBuilder.DropColumn(
                name: "started_at",
                table: "broadcasts");

            migrationBuilder.DropColumn(
                name: "status",
                table: "broadcasts");

            migrationBuilder.DropColumn(
                name: "tested_at",
                table: "broadcasts");

            migrationBuilder.DropColumn(
                name: "tested_text_hash",
                table: "broadcasts");
        }
    }
}
