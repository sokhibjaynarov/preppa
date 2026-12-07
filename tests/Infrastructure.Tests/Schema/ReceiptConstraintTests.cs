using Npgsql;
using Oshpazim.Domain.Finance;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Schema;

/// <summary>Step 16: what the database itself enforces on payment receipts and their deletion queue.</summary>
public sealed class ReceiptConstraintTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PaymentReceipt Receipt(CookGraph graph, ReceiptStatus status = ReceiptStatus.Pending, long? confirmed = null, long? orderId = null) => new()
    {
        CookId = graph.CookId,
        CookCustomerId = graph.CookCustomerId,
        OrderId = orderId ?? graph.OrderId,
        Status = status,
        AmountAtUpload = 35_000,
        ConfirmedAmount = confirmed,
        ObjectKey = $"{graph.CookId}/{Guid.CreateVersion7():N}",
        KeyId = "1",
        SizeBytes = 10,
        ClientRequestId = Guid.NewGuid(),
        UploadedBy = graph.CustomerUserId,
    };

    /// <summary>The graph already has a pending receipt on its order: a second live one is rejected, a rejected one is not.</summary>
    [Fact]
    public async Task OneLiveReceiptPerOrder()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.PaymentReceipts.Add(Receipt(graph, ReceiptStatus.Rejected));
            await db.SaveChangesAsync(Ct);
        }

        await using var again = fixture.CreateContext(cookId: null);
        again.PaymentReceipts.Add(Receipt(graph, ReceiptStatus.Confirmed, confirmed: 35_000));
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => again.SaveChangesAsync(Ct), "ux_payment_receipts_live_order");
    }

    [Fact]
    public async Task ConfirmedNeedsAConfirmedAmount_AndOnlyConfirmedHasOne()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var other = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.PaymentReceipts.Add(Receipt(graph, ReceiptStatus.Rejected, confirmed: 1));
        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db.SaveChangesAsync(Ct), "ck_payment_receipts_confirmed_amount");

        await using var db2 = fixture.CreateContext(cookId: null);
        db2.PaymentReceipts.Add(Receipt(other, ReceiptStatus.Confirmed, confirmed: null, orderId: other.OrderId));
        await DbAssert.ViolatesAsync(PostgresErrorCodes.CheckViolation, () => db2.SaveChangesAsync(Ct), "ck_payment_receipts_confirmed_amount");
    }

    [Fact]
    public async Task OrderOfAnotherCook_IsRejected()
    {
        var graph = await CookGraph.SeedAsync(fixture, Ct);
        var other = await CookGraph.SeedAsync(fixture, Ct);
        await using var db = fixture.CreateContext(cookId: null);
        db.PaymentReceipts.Add(Receipt(graph, ReceiptStatus.Rejected, orderId: other.OrderId));

        await DbAssert.ViolatesAsync(PostgresErrorCodes.ForeignKeyViolation, () => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task DeletionQueue_TakesAnObjectKeyOnce()
    {
        var key = $"1/{Guid.CreateVersion7():N}";
        await using (var db = fixture.CreateContext(cookId: null))
        {
            db.ReceiptDeletions.Add(new ReceiptDeletion { ObjectKey = key });
            await db.SaveChangesAsync(Ct);
        }

        await using var again = fixture.CreateContext(cookId: null);
        again.ReceiptDeletions.Add(new ReceiptDeletion { ObjectKey = key });
        await DbAssert.ViolatesAsync(PostgresErrorCodes.UniqueViolation, () => again.SaveChangesAsync(Ct));
    }
}
