using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Tests.Tenancy;

namespace Preppa.Infrastructure.Tests.Schema;

/// <summary>
/// CHECK rules on money and admin tables that the code never runs into, because it refuses such a value first: only a
/// write past the code shows that the database refuses it too.
/// </summary>
public sealed class CheckConstraintTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Step 11: a paid invoice has its time and its method, any other one has neither.</summary>
    [Theory]
    [InlineData("paid", false, null)]
    [InlineData("paid", true, null)]
    [InlineData("paid", false, "cash")]
    [InlineData("pending", true, "cash")]
    [InlineData("cancelled", false, "card")]
    public async Task Invoices_OnlyAPaidOneHasATimeAndAMethod(string status, bool hasTime, string? method)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        DateTimeOffset? paidAt = hasTime ? DateTimeOffset.UtcNow : null;

        await RefusedAsync(
            "ck_invoices_paid_consistent",
            $"UPDATE invoices SET status = {status}, paid_at = {paidAt}, method = {method} WHERE id = {graph.InvoiceId}");
    }

    /// <summary>Step 11: what an invoice's amount is made of is never negative.</summary>
    [Fact]
    public async Task Invoices_AmountAndItsPartsAreNotNegative()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await RefusedAsync("ck_invoices_amount_non_negative", $"UPDATE invoices SET amount = -1 WHERE id = {graph.InvoiceId}");
        await RefusedAsync("ck_invoices_monthly_price_non_negative", $"UPDATE invoices SET monthly_price = -1 WHERE id = {graph.InvoiceId}");
        await RefusedAsync("ck_invoices_per_order_price_non_negative", $"UPDATE invoices SET per_order_price = -1 WHERE id = {graph.InvoiceId}");
        await RefusedAsync("ck_invoices_order_count_non_negative", $"UPDATE invoices SET order_count = -1 WHERE id = {graph.InvoiceId}");
    }

    /// <summary>21-qadam: a site's name becomes a host, its Instagram name a link.</summary>
    [Theory]
    [InlineData("ck_cook_sites_slug", "Aziza", null)]
    [InlineData("ck_cook_sites_slug", "ab", null)]
    [InlineData("ck_cook_sites_slug", "xn--aziza", null)]
    [InlineData("ck_cook_sites_slug", "aziza-", null)]
    [InlineData("ck_cook_sites_instagram", "aziza", "a/b")]
    public async Task CookSites_NameAndInstagramHaveTheirForm(string constraint, string slug, string? instagram)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await RefusedAsync(constraint, $"UPDATE cook_sites SET slug = {slug}, instagram = {instagram} WHERE cook_id = {graph.CookId}");
    }

    [Fact]
    public async Task Orders_SourceIsAKnownOne_AndASiteCountsUpOnly()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await RefusedAsync("ck_orders_source", $"UPDATE orders SET source = 'shop' WHERE cook_id = {graph.CookId}");
        await RefusedAsync("ck_cook_site_days_non_negative", $"UPDATE cook_site_days SET carts = -1 WHERE cook_id = {graph.CookId}");
    }

    [Fact]
    public Task Plans_NameIsNotBlank() => RefusedAsync(
        "ck_plans_name_not_blank",
        $"INSERT INTO plans (name, monthly_price, per_order_price, trial_days, active) VALUES ('  ', 1, 0, 14, true)");

    /// <summary>There is no customer credit: a refund takes money back from an order, so it is negative and names the order.</summary>
    [Theory]
    [InlineData(1_000, true)]
    [InlineData(-1_000, false)]
    public async Task LedgerEntries_ARefundIsNegativeAndOnAnOrder(long amount, bool onAnOrder)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = graph.CookId,
            CookCustomerId = graph.CookCustomerId,
            Type = LedgerEntryType.Refund,
            Amount = amount,
            OrderId = onAnOrder ? graph.OrderId : null,
        });

        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_ledger_entries_amount_sign");
    }

    /// <summary>Nobody sells on credit (owner, 2026-12-07): an order is paid in cash or by card.</summary>
    [Fact]
    public async Task Orders_CreditIsNoPaymentMethod()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await RefusedAsync("ck_orders_payment_method", $"UPDATE orders SET payment_method = 'credit' WHERE id = {graph.OrderId}");
    }

    /// <summary>Step 14: a broadcast starts as a draft that has reached nobody.</summary>
    [Fact]
    public async Task Broadcasts_StartAsADraft_AndHaveAKnownStatus()
    {
        await using var db = fixture.CreateContext(cookId: null);

        var added = await db.Database.SqlQuery<string>(
            $"INSERT INTO broadcasts (text, audience, sent_count, failed_count) VALUES ('Yangilik', '{{}}', 0, 0) RETURNING status || ' ' || recipient_count AS \"Value\"")
            .ToListAsync(Ct);

        Assert.Equal(["draft 0"], added);
        await RefusedAsync(
            "ck_broadcasts_status",
            $"INSERT INTO broadcasts (text, audience, sent_count, failed_count, status) VALUES ('Yangilik', '{{}}', 0, 0, 'queued')");
    }

    /// <summary>Step 14: nobody acts as a cook without saying why (3 to 500 characters), and only an admin does.</summary>
    [Theory]
    [InlineData(2, "owner", "ck_impersonation_sessions_reason_length")]
    [InlineData(501, "owner", "ck_impersonation_sessions_reason_length")]
    [InlineData(20, "cook", "ck_impersonation_sessions_admin_role")]
    public async Task ImpersonationSessions_NeedAReasonAndAnAdminRole(int reasonLength, string role, string constraint)
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);

        await RefusedAsync(constraint, $"""
            INSERT INTO impersonation_sessions (admin_user_id, admin_role, cook_id, reason, can_write, code_hash, code_expires_at, expires_at)
            SELECT min(id), {role}, {graph.CookId}, {new string('x', reasonLength)}, false, {CookGraph.NewToken()}, now(), now() FROM admin_users
            """);
    }

    private async Task RefusedAsync(string constraint, FormattableString sql)
    {
        await using var db = fixture.CreateContext(cookId: null);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(sql, Ct));
        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
    }
}
