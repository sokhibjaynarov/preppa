using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Cooks;
using Preppa.Api.Customers;
using Preppa.Api.Deadlines;
using Preppa.Api.Telegram;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Orders;
using Preppa.Infrastructure.Images;
using Preppa.Infrastructure.Orders;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Conventions;
using Preppa.Infrastructure.Receipts;

namespace Preppa.Api.Receipts;

/// <summary>
/// Card payment receipts (SPEC "Karta cheki", step 16). The customer sends a receipt image for their own card order; the
/// cook sees it, confirms (the order is paid) or rejects it (with an optional plain-text reason). The image is stored
/// only encrypted, in a private bucket (<see cref="ReceiptFiles"/>): this API is the only way to it, and it answers only
/// the order's cook (never an admin acting as the cook) and the order's customer; anyone else gets 404.
/// </summary>
public static class ReceiptEndpoints
{
    public static IEndpointRouteBuilder MapReceiptEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var customer = endpoints.MapGroup("/api/customer/orders").RequireCustomerTenant();
        // The body is held in memory (at most 11 MB): above 64 KB ASP.NET Core would spool the plaintext image to a temp file.
        customer.MapPost("{id:long}/receipts", UploadAsync).AsPhotoUpload().RequireRateLimiting(RateLimits.Receipts)
            .WithMetadata(new RequestFormLimitsAttribute { MemoryBufferThreshold = (int)CookPhotos.MaxRequestBytes });
        customer.MapGet("{id:long}/receipts/{receiptId:long}/image", CustomerImageAsync);

        var cook = endpoints.MapGroup("/api/cook/orders").RequireCookTenant();
        cook.MapGet("{id:long}/receipts", CookListAsync);
        cook.MapGet("{id:long}/receipts/{receiptId:long}/image", CookImageAsync);
        cook.MapPost("{id:long}/receipts/{receiptId:long}/confirm", ConfirmAsync).RequireRateLimiting(RateLimits.Orders);
        cook.MapPost("{id:long}/receipts/{receiptId:long}/reject", RejectAsync).RequireRateLimiting(RateLimits.Orders);
        return endpoints;
    }

    internal static CustomerReceiptResponse ForCustomer(PaymentReceipt receipt) => new(
        receipt.Id, receipt.Status, receipt.AmountAtUpload, receipt.CardLast4, receipt.CardHolder, receipt.RejectReason,
        receipt.CreatedAt, receipt.DecidedAt, RejectedBySystem(receipt));

    /// <summary>The system rejects a waiting receipt with no decider (<c>PaymentReceipts.RejectBySystem</c>); a cook always has one.</summary>
    private static bool RejectedBySystem(PaymentReceipt receipt) => receipt.Status == ReceiptStatus.Rejected && receipt.DecidedBy is null;

    // ---- The customer ----

    private static async Task<Results<Created<CustomerReceiptResponse>, Ok<CustomerReceiptResponse>, NotFound, ProblemHttpResult>> UploadAsync(
        long id,
        IFormFile? file,
        [FromForm] Guid? clientRequestId,
        ClaimsPrincipal user,
        PreppaDbContext db,
        PaymentReceipts receipts,
        ReceiptFiles files,
        CookMessenger messenger,
        AfterCommit afterCommit,
        CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        if (profile is null)
        {
            return TypedResults.NotFound();
        }

        if (clientRequestId is not { } requestId || requestId == Guid.Empty)
        {
            return CookProblems.BadRequest("invalid_request", "Send clientRequestId (a UUID) with the receipt.");
        }

        var check = await receipts.CheckUploadAsync(id, profile.Id, requestId, cancellationToken);
        if (check.Error is { } refused)
        {
            return Problem(refused);
        }

        if (check.Receipt is { } repeat)
        {
            return TypedResults.Ok(ForCustomer(repeat));
        }

        if (file is null)
        {
            return CookPhotos.Problem(StatusCodes.Status400BadRequest, "file_required", "Send the receipt as multipart field 'file'.");
        }

        if (!files.IsConfigured)
        {
            return Unavailable();
        }

        // Read before the image is stored: after that nothing may fail between the stored object and its row (or deletion).
        var name = await db.Users.AsNoTracking().Where(row => row.Id == profile.UserId).Select(row => row.FirstName).SingleAsync(cancellationToken);
        StoredReceipt stored;
        try
        {
            await using var content = file.OpenReadStream();
            stored = await files.SaveAsync(content, profile.CookId, cancellationToken);
        }
        catch (ImageRejectedException rejected)
        {
            return CookPhotos.Problem(StatusCodes.Status400BadRequest, SnakeCaseEnum.ToSnakeCase(rejected.Reason.ToString()), "The image was rejected.");
        }
        catch (ImageStoreUnavailableException)
        {
            return Unavailable();
        }

        var result = await receipts.AddAsync(
            id,
            profile.Id,
            user.GetUserId(),
            requestId,
            stored,
            (receipt, order, ct) => messenger.NotifyAsync(
                order.CookId,
                "cook.receipt_uploaded",
                null,
                language =>
                [
                    ("name", name),
                    ("order", order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("amount", DeadlineSummary.Format(order.Total, language)),
                ],
                ct));
        if (result.Error is { } error)
        {
            return Problem(error);
        }

        afterCommit.Run();
        var body = ForCustomer(result.Receipt!);
        return result.Changed ? TypedResults.Created($"/api/customer/orders/{id}/receipts/{body.Id}", body) : TypedResults.Ok(body);
    }

    private static async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> CustomerImageAsync(
        long id,
        long receiptId,
        ClaimsPrincipal user,
        HttpContext http,
        PreppaDbContext db,
        ReceiptFiles files,
        ILogger<ReceiptFiles> logger,
        CancellationToken cancellationToken)
    {
        var profile = await CustomerSession.ProfileAsync(db, user, cancellationToken);
        var stored = profile is null
            ? null
            : await db.PaymentReceipts.Where(receipt => receipt.Id == receiptId && receipt.OrderId == id && receipt.CookCustomerId == profile.Id)
                .Select(receipt => new ImageRow(receipt.Id, receipt.ObjectKey, receipt.KeyId)).FirstOrDefaultAsync(cancellationToken);
        return await ImageAsync(stored, http, files, logger, cancellationToken);
    }

    // ---- The cook ----

    private static async Task<Results<Ok<CookReceiptsResponse>, NotFound>> CookListAsync(
        long id, PreppaDbContext db, CookViewer viewer, DueMenus dueMenus, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await MenuOfAsync(db, id, cancellationToken) is not long menuId)
        {
            return TypedResults.NotFound();
        }

        await dueMenus.CloseIfDueAsync(menuId, cancellationToken);
        return TypedResults.Ok(await CookViewAsync(db, id, viewer, time, cancellationToken));
    }

    private static async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> CookImageAsync(
        long id, long receiptId, HttpContext http, PreppaDbContext db, ReceiptFiles files, ILogger<ReceiptFiles> logger, CancellationToken cancellationToken)
    {
        var stored = await db.PaymentReceipts.Where(receipt => receipt.Id == receiptId && receipt.OrderId == id)
            .Select(receipt => new ImageRow(receipt.Id, receipt.ObjectKey, receipt.KeyId)).FirstOrDefaultAsync(cancellationToken);
        return await ImageAsync(stored, http, files, logger, cancellationToken);
    }

    /// <param name="Amount">
    /// What is left to pay on the order, as the cook saw it: another amount by now is 409 <c>amount_changed</c> with the
    /// current one. Null: not checked.
    /// </param>
    public sealed record ConfirmReceiptRequest(long? Amount = null);

    private static async Task<Results<Ok<CookReceiptsResponse>, NotFound, ProblemHttpResult>> ConfirmAsync(
        long id,
        long receiptId,
        ConfirmReceiptRequest? request,
        HttpContext http,
        PreppaDbContext db,
        PaymentReceipts receipts,
        BotTexts texts,
        BotOutbox outbox,
        DueMenus dueMenus,
        AfterCommit afterCommit,
        CookViewer viewer,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (await MenuOfAsync(db, id, cancellationToken) is not long menuId)
        {
            return TypedResults.NotFound();
        }

        // Past the deadline but not closed yet: close it first, so this becomes a confirm after the close.
        await dueMenus.CloseIfDueAsync(menuId, cancellationToken);
        var result = await receipts.ConfirmAsync(
            id,
            receiptId,
            http.GetAuditActor(),
            async (receipt, order, ct) =>
            {
                if (await CustomerChatAsync(db, order, ct) is { } chat)
                {
                    outbox.Send(chat.BotId, chat.TelegramUserId, await texts.GetAsync(
                        "bot.receipt_confirmed", chat.Language, order.CookId, ct, ("cook", chat.Cook), ("amount", DeadlineSummary.Format(receipt.ConfirmedAmount ?? order.Total, chat.Language))));
                }
            },
            cancellationToken,
            request?.Amount);
        return await DecisionAsync(result, id, db, afterCommit, viewer, time, cancellationToken);
    }

    public sealed record RejectReceiptRequest(string? Reason);

    private static async Task<Results<Ok<CookReceiptsResponse>, NotFound, ProblemHttpResult>> RejectAsync(
        long id,
        long receiptId,
        RejectReceiptRequest? request,
        HttpContext http,
        PreppaDbContext db,
        PaymentReceipts receipts,
        BotTexts texts,
        BotOutbox outbox,
        AfterCommit afterCommit,
        CookViewer viewer,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var result = await receipts.RejectAsync(
            id,
            receiptId,
            request?.Reason,
            http.GetAuditActor(),
            async (receipt, order, ct) =>
            {
                if (await CustomerChatAsync(db, order, ct) is { } chat)
                {
                    // Plain text (no parse_mode): the reason is the cook's own words, never markup.
                    var text = await texts.GetAsync("bot.receipt_rejected", chat.Language, order.CookId, ct, ("cook", chat.Cook));
                    if (receipt.RejectReason is { } reason)
                    {
                        text += await texts.GetAsync("bot.receipt_reason", chat.Language, order.CookId, ct, ("reason", reason));
                    }

                    outbox.Send(chat.BotId, chat.TelegramUserId, text);
                }
            },
            cancellationToken);
        return await DecisionAsync(result, id, db, afterCommit, viewer, time, cancellationToken);
    }

    private static async Task<Results<Ok<CookReceiptsResponse>, NotFound, ProblemHttpResult>> DecisionAsync(
        ReceiptResult result, long orderId, PreppaDbContext db, AfterCommit afterCommit, CookViewer viewer, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (result.Error is { } error)
        {
            return error switch
            {
                ReceiptError.NotFound => TypedResults.NotFound(),
                ReceiptError.AmountChanged => CookProblems.AmountChanged(result.Amount),
                _ => Problem(error),
            };
        }

        afterCommit.Run();
        return TypedResults.Ok(await CookViewAsync(db, orderId, viewer, time, cancellationToken));
    }

    /// <summary>The order as the panel shows it, its receipts newest first, and the card they are checked against.</summary>
    private static async Task<CookReceiptsResponse> CookViewAsync(
        PreppaDbContext db, long orderId, CookViewer viewer, TimeProvider time, CancellationToken cancellationToken)
    {
        var order = (await CookOrderEndpoints.LoadAsync(db, [orderId], viewer, time, cancellationToken)).Single();
        var card = PaymentCard.Parse(await db.Cooks.AsNoTracking().Select(cook => cook.PaymentDetails).SingleAsync(cancellationToken));
        var rows = await db.PaymentReceipts.AsNoTracking().Where(receipt => receipt.OrderId == orderId)
            .OrderByDescending(receipt => receipt.Id).ToListAsync(cancellationToken);
        var receipts = rows.Select(receipt => new CookReceiptResponse(
                receipt.Id,
                receipt.Status,
                receipt.AmountAtUpload,
                receipt.ConfirmedAmount,
                receipt.CardLast4,
                receipt.CardHolder,
                CardChanged: receipt.CardLast4 != card?.Last4,
                AmountChanged: receipt.Status == ReceiptStatus.Pending && receipt.AmountAtUpload != order.Total,
                receipt.RejectReason,
                receipt.CreatedAt,
                receipt.DecidedAt,
                RejectedBySystem(receipt)))
            .ToList();
        return new CookReceiptsResponse(
            order, receipts, Math.Max(0, PaymentReceipt.AttemptsPerOrder - rows.Count), viewer.Card(CustomerProfileEndpoints.Card(card?.ToJson())));
    }

    // ---- Shared ----

    /// <summary>
    /// Decrypts and returns the image: never cached by anyone (<c>private, no-store</c>), never sniffed. 404 for a
    /// receipt that is not the caller's (<paramref name="stored"/> null) or whose object is gone; 503 when R2 is down
    /// or the object does not decrypt (tampered, or its key is not configured). A failed decrypt is logged as an error
    /// (receipt id and key id only): it means a lost or wrong key, or a changed object, and needs the owner.
    /// </summary>
    private static async Task<Results<FileContentHttpResult, NotFound, ProblemHttpResult>> ImageAsync(
        ImageRow? stored, HttpContext http, ReceiptFiles files, ILogger<ReceiptFiles> logger, CancellationToken cancellationToken)
    {
        if (stored is null)
        {
            return TypedResults.NotFound();
        }

        byte[]? image;
        try
        {
            image = await files.ReadAsync(stored.ObjectKey, cancellationToken);
        }
        catch (ImageStoreUnavailableException)
        {
            return Unavailable();
        }
        catch (CryptographicException)
        {
            logger.LogError("Receipt {ReceiptId} did not decrypt (key id {KeyId}): a lost or wrong key, or a changed object.", stored.Id, stored.KeyId);
            return Unavailable();
        }

        if (image is null)
        {
            return TypedResults.NotFound();
        }

        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.File(image, "image/webp");
    }

    private sealed record ImageRow(long Id, string ObjectKey, string KeyId);

    private static Task<long?> MenuOfAsync(PreppaDbContext db, long orderId, CancellationToken cancellationToken) =>
        db.Orders.Where(order => order.Id == orderId).Select(order => (long?)order.MenuId).FirstOrDefaultAsync(cancellationToken);

    private sealed record CustomerChat(long BotId, long TelegramUserId, Domain.Users.Language Language, string Cook);

    /// <summary>The customer's chat with the cook's bot, when the bot may message them (<c>can_message</c>); null otherwise.</summary>
    private static async Task<CustomerChat?> CustomerChatAsync(PreppaDbContext db, Order order, CancellationToken cancellationToken)
    {
        var customer = await db.CookCustomers.AsNoTracking()
            .Where(profile => profile.Id == order.CookCustomerId && profile.CanMessage
                && profile.User.TelegramUserId != null && profile.User.DeletedAt == null)
            .Select(profile => new { TelegramUserId = profile.User.TelegramUserId!.Value, profile.User.Language })
            .FirstOrDefaultAsync(cancellationToken);
        var bot = await db.CookBots.AsNoTracking().Where(row => row.Status == CookBotStatus.Active)
            .Select(row => (long?)row.BotId).FirstOrDefaultAsync(cancellationToken);
        if (customer is null || bot is not long botId)
        {
            return null;
        }

        var cook = await db.Cooks.AsNoTracking().Select(row => row.DisplayName).SingleAsync(cancellationToken);
        return new CustomerChat(botId, customer.TelegramUserId, customer.Language, cook);
    }

    private static ProblemHttpResult Unavailable() =>
        CookPhotos.Problem(StatusCodes.Status503ServiceUnavailable, "receipts_unavailable", "Receipt storage is not available.");

    private static ProblemHttpResult Problem(ReceiptError error) => error switch
    {
        ReceiptError.NotFound => CookProblems.Problem(StatusCodes.Status404NotFound, "not_found", "Not found."),
        ReceiptError.NotCard => CookProblems.Conflict("receipt_not_card", "Receipts are only for orders paid by card transfer."),
        ReceiptError.OrderCancelled => CookProblems.Conflict("order_cancelled", "The order is cancelled."),
        ReceiptError.ReceiptExists => CookProblems.Conflict("receipt_exists", "The order already has a receipt waiting or accepted."),
        ReceiptError.AttemptsExceeded => CookProblems.Conflict("receipt_attempts_exceeded", "No more receipts can be sent for this order."),
        ReceiptError.ReceiptConfirmed => CookProblems.Conflict("receipt_confirmed", "The receipt is accepted."),
        ReceiptError.ReceiptRejected => CookProblems.Conflict("receipt_rejected", "The receipt was rejected."),
        ReceiptError.PendingCourierPayments => CookProblems.Conflict("pending_courier_payments", "Confirm or reject the courier's cash first."),
        ReceiptError.ReasonTooLong => CookProblems.BadRequest("reason_too_long", "The reason is at most 200 characters."),
        ReceiptError.RequestIdInUse => CookProblems.Conflict("request_id_in_use", "This request id belongs to another receipt."),
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };
}
