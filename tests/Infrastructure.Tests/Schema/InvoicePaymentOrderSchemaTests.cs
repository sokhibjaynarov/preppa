using Microsoft.EntityFrameworkCore;
using Npgsql;
using Preppa.Domain.Finance;
using Preppa.Infrastructure.Tests.Tenancy;

namespace Preppa.Infrastructure.Tests.Schema;

/// <summary>
/// Step 19c: what the database enforces on invoice payment methods and on the WLCM orders of an invoice
/// (one live order per invoice; customer payments keep only cash and card).
/// </summary>
public sealed class InvoicePaymentOrderSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static InvoicePaymentOrder Order(CookGraph graph, InvoicePaymentOrderStatus status, int attempt) => new()
    {
        CookId = graph.CookId,
        InvoiceId = graph.InvoiceId,
        Attempt = attempt,
        ExternalId = $"test-inv-{graph.InvoiceId}-{attempt}-{Guid.NewGuid():N}",
        Amount = 99_000,
        Status = status,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task InvoiceMethod_AcceptsAppNames_PaymentsMethodDoesNot()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);

        var updated = await db.Database.ExecuteSqlAsync(
            $"UPDATE invoices SET status = 'paid', paid_at = now(), method = 'uzum' WHERE id = {graph.InvoiceId}", Ct);
        Assert.Equal(1, updated);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE invoices SET method = 'uzqr' WHERE id = {graph.InvoiceId}", Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE payments SET method = 'uzum' WHERE id = {graph.PaymentId}", Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_payments_method", error.ConstraintName);
    }

    [Fact]
    public async Task LiveOrder_OnePerInvoice()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            // A finished order (cancelled, paid, unapplied) leaves room for a live one.
            db.InvoicePaymentOrders.AddRange(
                Order(graph, InvoicePaymentOrderStatus.Cancelled, 1),
                Order(graph, InvoicePaymentOrderStatus.Paid, 2),
                Order(graph, InvoicePaymentOrderStatus.Unknown, 3),
                Order(graph, InvoicePaymentOrderStatus.Open, 4));
            await db.SaveChangesAsync(Ct);
        }

        await using var again = fixture.CreateContext(cookId: null);
        again.InvoicePaymentOrders.Add(Order(graph, InvoicePaymentOrderStatus.Creating, 5));
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => again.SaveChangesAsync(Ct), "ux_invoice_payment_orders_live");
    }

    [Fact]
    public async Task ExternalIdAndWlcmOrderId_AreUnique()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var first = Order(graph, InvoicePaymentOrderStatus.Cancelled, 1);
        first.WlcmOrderId = graph.InvoiceId * 1000 + 7;
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.InvoicePaymentOrders.Add(first);
            await db.SaveChangesAsync(Ct);
        }

        await using var sameExternal = fixture.CreateContext(cookId: null);
        var duplicate = Order(graph, InvoicePaymentOrderStatus.Cancelled, 2);
        duplicate.ExternalId = first.ExternalId;
        sameExternal.InvoicePaymentOrders.Add(duplicate);
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => sameExternal.SaveChangesAsync(Ct));

        await using var sameWlcm = fixture.CreateContext(cookId: null);
        var twin = Order(graph, InvoicePaymentOrderStatus.Cancelled, 3);
        twin.WlcmOrderId = first.WlcmOrderId;
        sameWlcm.InvoicePaymentOrders.Add(twin);
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => sameWlcm.SaveChangesAsync(Ct));
    }
}
