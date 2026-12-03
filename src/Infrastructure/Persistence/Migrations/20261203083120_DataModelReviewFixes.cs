using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// SPEC review decisions for the data model:
    /// phone customers (users.telegram_user_id nullable), menu_posts as publish targets,
    /// CloseDeadlines failure columns, revocable courier links, audit_log actors and cook scope,
    /// and v_cook_daily_stats counting each order on its menu's date.
    /// </summary>
    public partial class DataModelReviewFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Recreated at the end with orders counted on their menu's date.
            migrationBuilder.Sql("DROP MATERIALIZED VIEW v_cook_daily_stats;");

            // --- audit_log: actor columns replace admin_user_id; existing rows keep their admin as the actor.
            migrationBuilder.AddColumn<string>(
                name: "actor_type",
                table: "audit_log",
                type: "text",
                nullable: false,
                defaultValue: "system");

            migrationBuilder.AddColumn<long>(
                name: "actor_user_id",
                table: "audit_log",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "cook_id",
                table: "audit_log",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "courier_link_id",
                table: "audit_log",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE audit_log AS entry
                SET actor_type = admin.role, actor_user_id = admin.user_id, cook_id = entry.impersonating_cook_id
                FROM admin_users AS admin
                WHERE admin.id = entry.admin_user_id;
                """);
            migrationBuilder.Sql("ALTER TABLE audit_log ALTER COLUMN actor_type DROP DEFAULT;");

            migrationBuilder.DropForeignKey(
                name: "fk_audit_log_admin_users_admin_user_id",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_admin_user_id",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "admin_user_id",
                table: "audit_log");

            // --- users: phone customers have no Telegram id.
            migrationBuilder.AlterColumn<long>(
                name: "telegram_user_id",
                table: "users",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            // --- menu_posts: a row is a publish target; rows that exist already were sent posts.
            migrationBuilder.AlterColumn<long>(
                name: "message_id",
                table: "menu_posts",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<string>(
                name: "error",
                table: "menu_posts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "posted_at",
                table: "menu_posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "menu_posts",
                type: "text",
                nullable: false,
                defaultValue: "posted");

            migrationBuilder.Sql("UPDATE menu_posts SET posted_at = created_at;");
            migrationBuilder.Sql("ALTER TABLE menu_posts ALTER COLUMN status DROP DEFAULT;");

            // --- daily_menus: CloseDeadlines bookkeeping.
            migrationBuilder.AddColumn<int>(
                name: "close_failures",
                table: "daily_menus",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "last_close_error",
                table: "daily_menus",
                type: "text",
                nullable: true);

            migrationBuilder.Sql("ALTER TABLE daily_menus ALTER COLUMN close_failures DROP DEFAULT;");

            // --- courier_links: revoked, never deleted.
            migrationBuilder.AlterColumn<string>(
                name: "token",
                table: "courier_links",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "revoked_at",
                table: "courier_links",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users",
                sql: "telegram_user_id IS NOT NULL OR phone IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_menu_posts_posted_has_message",
                table: "menu_posts",
                sql: "(status = 'posted') = (message_id IS NOT NULL AND posted_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_menu_posts_status",
                table: "menu_posts",
                sql: "status IN ('pending', 'posted', 'failed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_daily_menus_close_failures_non_negative",
                table: "daily_menus",
                sql: "close_failures >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_courier_links_token_or_revoked",
                table: "courier_links",
                sql: "(token IS NULL) = (revoked_at IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_actor_user_id",
                table: "audit_log",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_cook_id",
                table: "audit_log",
                column: "cook_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_courier_link_id_cook_id",
                table: "audit_log",
                columns: new[] { "courier_link_id", "cook_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_log_actor_type",
                table: "audit_log",
                sql: "actor_type IN ('owner', 'support', 'cook', 'courier', 'system')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_log_actor_user",
                table: "audit_log",
                sql: "(actor_type IN ('owner', 'support', 'cook')) = (actor_user_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_log_cook",
                table: "audit_log",
                sql: "actor_type NOT IN ('cook', 'courier') OR cook_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_log_courier_link",
                table: "audit_log",
                sql: "(actor_type = 'courier') = (courier_link_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_audit_log_cooks_cook_id",
                table: "audit_log",
                column: "cook_id",
                principalTable: "cooks",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_audit_log_courier_links_courier_link_id_cook_id",
                table: "audit_log",
                columns: new[] { "courier_link_id", "cook_id" },
                principalTable: "courier_links",
                principalColumns: new[] { "id", "cook_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_audit_log_users_actor_user_id",
                table: "audit_log",
                column: "actor_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // An order counts on its menu's date (SPEC "Metrikalar ta'riflari"), whenever it was placed,
            // so a menu and its pre-orders from the evening before land on the same day.
            // sum(bigint) is numeric in PostgreSQL; the cast keeps gmv in whole so'm as bigint.
            migrationBuilder.Sql("""
                CREATE MATERIALIZED VIEW v_cook_daily_stats AS
                WITH menu_days AS (
                    SELECT cook_id, date
                    FROM daily_menus
                    WHERE status IN ('open', 'closed', 'delivered')
                    GROUP BY cook_id, date
                ), order_days AS (
                    SELECT o.cook_id,
                           m.date,
                           count(*) AS orders,
                           sum(o.total)::bigint AS gmv,
                           count(DISTINCT o.cook_customer_id) AS unique_customers
                    FROM orders o
                    JOIN daily_menus m ON m.id = o.menu_id AND m.cook_id = o.cook_id
                    WHERE o.status <> 'cancelled'
                    GROUP BY o.cook_id, m.date
                )
                SELECT coalesce(m.cook_id, o.cook_id) AS cook_id,
                       coalesce(m.date, o.date) AS date,
                       m.cook_id IS NOT NULL AS menu_published,
                       coalesce(o.orders, 0) AS orders,
                       coalesce(o.gmv, 0) AS gmv,
                       coalesce(o.unique_customers, 0) AS unique_customers
                FROM menu_days m
                FULL JOIN order_days o ON o.cook_id = m.cook_id AND o.date = m.date;
                """);

            // REFRESH MATERIALIZED VIEW CONCURRENTLY requires a unique index.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_v_cook_daily_stats_cook_id_date ON v_cook_daily_stats (cook_id, date);");
        }

        /// <inheritdoc />
        /// <remarks>
        /// Fails instead of losing data when the old schema cannot hold it: audit rows without an admin actor,
        /// or several phone customers (old schema: NOT NULL unique telegram_user_id).
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP MATERIALIZED VIEW v_cook_daily_stats;");

            migrationBuilder.DropForeignKey(
                name: "fk_audit_log_cooks_cook_id",
                table: "audit_log");

            migrationBuilder.DropForeignKey(
                name: "fk_audit_log_courier_links_courier_link_id_cook_id",
                table: "audit_log");

            migrationBuilder.DropForeignKey(
                name: "fk_audit_log_users_actor_user_id",
                table: "audit_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_telegram_or_phone",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_menu_posts_posted_has_message",
                table: "menu_posts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_menu_posts_status",
                table: "menu_posts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_daily_menus_close_failures_non_negative",
                table: "daily_menus");

            migrationBuilder.DropCheckConstraint(
                name: "ck_courier_links_token_or_revoked",
                table: "courier_links");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_actor_user_id",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_cook_id",
                table: "audit_log");

            migrationBuilder.DropIndex(
                name: "ix_audit_log_courier_link_id_cook_id",
                table: "audit_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_log_actor_type",
                table: "audit_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_log_actor_user",
                table: "audit_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_log_cook",
                table: "audit_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_log_courier_link",
                table: "audit_log");

            // Unsent publish targets did not exist in the old schema; revoked links get a dead token.
            migrationBuilder.Sql("DELETE FROM menu_posts WHERE status <> 'posted';");
            migrationBuilder.Sql("UPDATE courier_links SET token = 'revoked-' || id WHERE token IS NULL;");

            migrationBuilder.AddColumn<long>(
                name: "admin_user_id",
                table: "audit_log",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE audit_log AS entry
                SET admin_user_id = admin.id
                FROM admin_users AS admin
                WHERE admin.user_id = entry.actor_user_id AND entry.actor_type IN ('owner', 'support');
                """);
            migrationBuilder.Sql("ALTER TABLE audit_log ALTER COLUMN admin_user_id SET NOT NULL;");

            migrationBuilder.DropColumn(
                name: "error",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "posted_at",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "status",
                table: "menu_posts");

            migrationBuilder.DropColumn(
                name: "close_failures",
                table: "daily_menus");

            migrationBuilder.DropColumn(
                name: "last_close_error",
                table: "daily_menus");

            migrationBuilder.DropColumn(
                name: "revoked_at",
                table: "courier_links");

            migrationBuilder.DropColumn(
                name: "actor_type",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "actor_user_id",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "cook_id",
                table: "audit_log");

            migrationBuilder.DropColumn(
                name: "courier_link_id",
                table: "audit_log");

            migrationBuilder.Sql("ALTER TABLE users ALTER COLUMN telegram_user_id SET NOT NULL;");
            migrationBuilder.Sql("ALTER TABLE menu_posts ALTER COLUMN message_id SET NOT NULL;");
            migrationBuilder.Sql("ALTER TABLE courier_links ALTER COLUMN token SET NOT NULL;");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_admin_user_id",
                table: "audit_log",
                column: "admin_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_audit_log_admin_users_admin_user_id",
                table: "audit_log",
                column: "admin_user_id",
                principalTable: "admin_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE MATERIALIZED VIEW v_cook_daily_stats AS
                WITH menu_days AS (
                    SELECT cook_id, date
                    FROM daily_menus
                    WHERE status IN ('open', 'closed', 'delivered')
                    GROUP BY cook_id, date
                ), order_days AS (
                    SELECT cook_id,
                           (created_at AT TIME ZONE 'Asia/Tashkent')::date AS date,
                           count(*) AS orders,
                           sum(total)::bigint AS gmv,
                           count(DISTINCT cook_customer_id) AS unique_customers
                    FROM orders
                    WHERE status <> 'cancelled'
                    GROUP BY 1, 2
                )
                SELECT coalesce(m.cook_id, o.cook_id) AS cook_id,
                       coalesce(m.date, o.date) AS date,
                       m.cook_id IS NOT NULL AS menu_published,
                       coalesce(o.orders, 0) AS orders,
                       coalesce(o.gmv, 0) AS gmv,
                       coalesce(o.unique_customers, 0) AS unique_customers
                FROM menu_days m
                FULL JOIN order_days o ON o.cook_id = m.cook_id AND o.date = m.date;
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_v_cook_daily_stats_cook_id_date ON v_cook_daily_stats (cook_id, date);");
        }
    }
}
