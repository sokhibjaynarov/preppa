using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oshpazim.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// v_cook_daily_stats (SPEC "Metrikalar ta'riflari"): one row per cook and Asia/Tashkent day.
    /// A later migration that changes a column this view reads (orders.cook_id, created_at, status,
    /// total, cook_customer_id; daily_menus.cook_id, date, status) must drop and recreate the view.
    /// </summary>
    public partial class CookDailyStatsView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Menu day: daily_menus.date. Order day: created_at in Asia/Tashkent, so an order at
            // 00:30 Tashkent (19:30 UTC the day before) counts on the Tashkent day.
            // sum(bigint) is numeric in PostgreSQL; the cast keeps gmv in whole so'm as bigint.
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

            // REFRESH MATERIALIZED VIEW CONCURRENTLY requires a unique index.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_v_cook_daily_stats_cook_id_date ON v_cook_daily_stats (cook_id, date);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP MATERIALIZED VIEW v_cook_daily_stats;");
        }
    }
}
