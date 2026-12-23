using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Preppa.Api.Auth;
using Preppa.Api.Telegram.Outbox;
using Preppa.Domain.Platform;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;
using Preppa.Infrastructure.Telegram.Bots;

namespace Preppa.Api.Admin;

public sealed record BroadcastRequest(string? Text, string? Audience);

public sealed record BroadcastSaved(long Id, int RecipientCount);

/// <param name="RecipientCount">A draft's is counted now (whom a send would reach), a sent one's is the number its send went to.</param>
/// <param name="Tested">The current text was sent to the owner as a test: "send" is allowed.</param>
/// <param name="Sent">Messages Telegram took, <c>Failed</c> those it refused for good, <c>Pending</c> those still in the outbox.</param>
public sealed record BroadcastDto(
    long Id,
    string Text,
    BroadcastAudience Audience,
    BroadcastStatus Status,
    int RecipientCount,
    bool Tested,
    DateTimeOffset? TestedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    int Sent,
    int Failed,
    int Pending);

/// <summary>
/// "Xabarnoma" (SPEC "Super-admin panel": owner only): a draft, a test to the owner's own chat with the exact text, then
/// one send. The send is a compare-and-set <c>draft → sending</c> that needs the tested hash of the current text, and
/// queues one platform-bot message per recipient in the same transaction (<c>alert_key = broadcast:&lt;id&gt;</c>, unique
/// per chat: one message per cook). The results come from the outbox rows; the list marks a broadcast sent, with its
/// counts stored, the first time it sees nothing pending.
/// </summary>
public static class BroadcastEndpoints
{
    public const int PageSize = 50;

    private static readonly string[] Filters = [TenantFilter.Name];

    private static readonly Dictionary<string, BroadcastAudience> Audiences = Enum.GetValues<BroadcastAudience>()
        .ToDictionary(audience => audience.ToString().ToLowerInvariant());

    private static readonly Dictionary<BroadcastStatus, string> StatusNames = new()
    {
        [BroadcastStatus.Draft] = "draft",
        [BroadcastStatus.Sending] = "sending",
        [BroadcastStatus.Sent] = "sent",
    };

    public static IEndpointRouteBuilder MapBroadcastEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/broadcasts").RequireAuthorization(Policies.Owner);
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapPut("{id:long}", UpdateAsync);
        group.MapPost("{id:long}/test", TestAsync);
        group.MapPost("{id:long}/send", SendAsync);
        return endpoints;
    }

    private static async Task<Ok<List<BroadcastDto>>> ListAsync(
        PreppaDbContext db, Broadcasts broadcasts, PlatformBot platformBot, CancellationToken cancellationToken)
    {
        var rows = await db.Broadcasts.AsNoTracking().OrderByDescending(row => row.Id).Take(PageSize).ToListAsync(cancellationToken);
        var botId = platformBot.Id;
        var keys = rows.Where(row => row.Status == BroadcastStatus.Sending).Select(row => Key(row.Id)).ToList();
        var counts = keys.Count == 0
            ? []
            : (await db.OutboxMessages.AsNoTracking()
                .Where(message => message.BotId == botId && message.AlertKey != null && keys.Contains(message.AlertKey))
                .GroupBy(message => message.AlertKey!)
                .Select(group => new
                {
                    Key = group.Key,
                    Sent = group.Count(message => message.SentAt != null),
                    Failed = group.Count(message => message.SentAt == null && message.FailedAt != null),
                    Pending = group.Count(message => message.SentAt == null && message.FailedAt == null),
                })
                .ToListAsync(cancellationToken)).ToDictionary(row => row.Key, row => (row.Sent, row.Failed, row.Pending));

        // Cooks join, leave and pay after a draft was saved: its stored number says whom it would have reached that day.
        var draftRecipients = new Dictionary<BroadcastAudience, int>();
        foreach (var audience in rows.Where(row => row.Status == BroadcastStatus.Draft).Select(row => ReadAudience(row.Audience)).Distinct())
        {
            draftRecipients[audience] = (await broadcasts.RecipientsAsync(audience, cancellationToken)).Count;
        }

        var items = new List<BroadcastDto>();
        foreach (var row in rows)
        {
            var (sent, failed, pending) = row.Status switch
            {
                BroadcastStatus.Sent => (row.SentCount, row.FailedCount, 0),
                BroadcastStatus.Sending => counts.GetValueOrDefault(Key(row.Id)),
                _ => (0, 0, 0),
            };
            var status = row.Status;
            if (status == BroadcastStatus.Sending && pending == 0)
            {
                // Every message is settled: store the counts once (the compare-and-set makes concurrent lists agree).
                await db.Broadcasts.Where(broadcast => broadcast.Id == row.Id && broadcast.Status == BroadcastStatus.Sending)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(broadcast => broadcast.Status, BroadcastStatus.Sent)
                        .SetProperty(broadcast => broadcast.SentCount, sent)
                        .SetProperty(broadcast => broadcast.FailedCount, failed), cancellationToken);
                status = BroadcastStatus.Sent;
            }

            var recipients = status == BroadcastStatus.Draft ? draftRecipients[ReadAudience(row.Audience)] : row.RecipientCount;
            items.Add(ToDto(row, status, recipients, sent, failed, pending));
        }

        return TypedResults.Ok(items);
    }

    private static async Task<Results<Ok<BroadcastSaved>, ValidationProblem>> CreateAsync(
        BroadcastRequest request, ClaimsPrincipal user, PreppaDbContext db, Broadcasts broadcasts, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!TryValidate(request, out var text, out var audience, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var recipients = await broadcasts.RecipientsAsync(audience, cancellationToken);
        var adminId = await AdminIdAsync(db, user, cancellationToken);
        var broadcast = new Broadcast
        {
            Text = text,
            Audience = AudienceJson(audience),
            CreatedBy = adminId,
            RecipientCount = recipients.Count,
            CreatedAt = time.GetUtcNow(),
        };

        // The audit row needs the draft's id, so there are two writes: one transaction keeps them together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Broadcasts.Add(broadcast);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLog.Add(Audit(user, "broadcast.create", broadcast, before: null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new BroadcastSaved(broadcast.Id, recipients.Count));
    }

    private static async Task<Results<Ok<BroadcastSaved>, ValidationProblem, NotFound, Conflict>> UpdateAsync(
        long id, BroadcastRequest request, ClaimsPrincipal user, PreppaDbContext db, Broadcasts broadcasts,
        CancellationToken cancellationToken)
    {
        if (!TryValidate(request, out var text, out var audience, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        var broadcast = await db.Broadcasts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (broadcast is null)
        {
            return TypedResults.NotFound();
        }

        if (broadcast.Status != BroadcastStatus.Draft)
        {
            return NotDraft();
        }

        var recipients = await broadcasts.RecipientsAsync(audience, cancellationToken);
        var before = Snapshot(broadcast);
        var audienceJson = AudienceJson(audience);

        // The status is part of the update: a send that wins the race leaves nothing to change. The tested hash stays when
        // only the text-neutral parts are saved (a changed text no longer matches it); a changed audience clears the test,
        // because the test vouched for the text going to that audience.
        var audienceChanged = ReadAudience(broadcast.Audience) != audience;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var changed = await db.Broadcasts.Where(row => row.Id == id && row.Status == BroadcastStatus.Draft && row.Audience == broadcast.Audience)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.Text, text)
                .SetProperty(row => row.Audience, audienceJson)
                .SetProperty(row => row.TestedAt, row => audienceChanged ? null : row.TestedAt)
                .SetProperty(row => row.TestedTextHash, row => audienceChanged ? null : row.TestedTextHash)
                .SetProperty(row => row.RecipientCount, recipients.Count), cancellationToken);
        if (changed == 0)
        {
            return NotDraft();
        }

        broadcast.Text = text;
        broadcast.Audience = audienceJson;
        if (audienceChanged)
        {
            broadcast.TestedAt = null;
            broadcast.TestedTextHash = null;
        }

        broadcast.RecipientCount = recipients.Count;
        db.AuditLog.Add(Audit(user, "broadcast.update", broadcast, before));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new BroadcastSaved(id, recipients.Count));
    }

    private static async Task<Results<NoContent, ValidationProblem, NotFound, Conflict>> TestAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, BotOutbox outbox, PlatformBot platformBot, TimeProvider time,
        CancellationToken cancellationToken)
    {
        var broadcast = await db.Broadcasts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (broadcast is null)
        {
            return TypedResults.NotFound();
        }

        if (broadcast.Status != BroadcastStatus.Draft)
        {
            return NotDraft();
        }

        var userId = user.GetUserId();
        var chatId = await db.Users.IgnoreQueryFilters(Filters).Where(row => row.Id == userId).Select(row => row.TelegramUserId).SingleOrDefaultAsync(cancellationToken);
        if (chatId is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["telegram"] = ["The test goes to your Telegram chat with the platform bot, and your account has none."],
            });
        }

        var hash = Broadcasts.HashText(broadcast.Text);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var marked = await db.Broadcasts.Where(row => row.Id == id && row.Status == BroadcastStatus.Draft && row.Text == broadcast.Text)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.TestedAt, time.GetUtcNow())
                .SetProperty(row => row.TestedTextHash, hash), cancellationToken);
        if (marked == 0)
        {
            return NotDraft();
        }

        outbox.Send(platformBot.Id, chatId.Value, broadcast.Text);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<BroadcastSaved>, NotFound, Conflict, ProblemHttpResult>> SendAsync(
        long id, ClaimsPrincipal user, PreppaDbContext db, Broadcasts broadcasts, BotOutbox outbox, PlatformBot platformBot,
        TimeProvider time, CancellationToken cancellationToken)
    {
        var broadcast = await db.Broadcasts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (broadcast is null)
        {
            return TypedResults.NotFound();
        }

        var audience = ReadAudience(broadcast.Audience);
        var hash = Broadcasts.HashText(broadcast.Text);
        var text = broadcast.Text;
        var recipients = await broadcasts.RecipientsAsync(audience, cancellationToken);
        var now = time.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The one gate: still a draft, tested with exactly this text, and still the audience the recipients above were read
        // for (an audience change clears the test, and this match also catches one that lands in between). A second send
        // waits for the first's row lock and then finds no draft left.
        var claimed = await db.Broadcasts.Where(row =>
                row.Id == id && row.Status == BroadcastStatus.Draft && row.Text == text && row.TestedTextHash == hash
                && row.Audience == broadcast.Audience)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.Status, BroadcastStatus.Sending)
                .SetProperty(row => row.StartedAt, now)
                .SetProperty(row => row.RecipientCount, recipients.Count), cancellationToken);
        if (claimed == 0)
        {
            await transaction.RollbackAsync(cancellationToken);

            // Still a draft: not tested with this exact text and audience (another tab changed them). Nobody got anything, and
            // the panel must not say "already sent".
            return await db.Broadcasts.AnyAsync(row => row.Id == id && row.Status == BroadcastStatus.Draft, cancellationToken)
                ? TypedResults.Problem(title: "broadcast_not_tested", statusCode: StatusCodes.Status409Conflict)
                : NotDraft();
        }

        foreach (var recipient in recipients)
        {
            outbox.Send(platformBot.Id, recipient.ChatId, text, alertKey: Key(id));
        }

        var sending = new Broadcast
        {
            Id = id,
            Text = text,
            Audience = broadcast.Audience,
            Status = BroadcastStatus.Sending,
            RecipientCount = recipients.Count,
            StartedAt = now,
        };
        db.AuditLog.Add(Audit(user, "broadcast.send", sending, Snapshot(broadcast)));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new BroadcastSaved(id, recipients.Count));
    }

    private static string Key(long id) => "broadcast:" + id.ToString(CultureInfo.InvariantCulture);

    private static Conflict NotDraft() => TypedResults.Conflict();

    private static bool TryValidate(
        BroadcastRequest request, out string text, out BroadcastAudience audience, out Dictionary<string, string[]> errors)
    {
        errors = [];
        text = request.Text?.Trim() ?? string.Empty;
        if (text.Length is 0 or > Broadcasts.MaxTextLength)
        {
            errors["text"] = [$"The text must be 1 to {Broadcasts.MaxTextLength} characters."];
        }

        audience = default;
        if (request.Audience is null || !Audiences.TryGetValue(request.Audience, out audience))
        {
            errors["audience"] = [$"audience must be one of: {string.Join(", ", Audiences.Keys)}."];
        }

        return errors.Count == 0;
    }

    private static string AudienceJson(BroadcastAudience audience) =>
        new JsonObject { ["audience"] = audience.ToString().ToLowerInvariant() }.ToJsonString();

    private static BroadcastAudience ReadAudience(string json) =>
        Audiences[JsonNode.Parse(json)!["audience"]!.GetValue<string>()];

    private static async Task<long> AdminIdAsync(PreppaDbContext db, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var userId = user.GetUserId();
        return await db.AdminUsers.AsNoTracking().Where(row => row.UserId == userId).Select(row => row.Id).SingleAsync(cancellationToken);
    }

    private static BroadcastDto ToDto(Broadcast row, BroadcastStatus status, int recipients, int sent, int failed, int pending) => new(
        row.Id,
        row.Text,
        ReadAudience(row.Audience),
        status,
        recipients,
        row.TestedTextHash == Broadcasts.HashText(row.Text),
        row.TestedAt,
        row.CreatedAt,
        row.StartedAt,
        sent,
        failed,
        pending);

    private static AuditLogEntry Audit(ClaimsPrincipal user, string action, Broadcast broadcast, string? before) => new()
    {
        ActorType = AuditActorType.Owner,
        ActorUserId = user.GetUserId(),
        Action = action,
        Entity = "broadcast",
        EntityId = broadcast.Id.ToString(CultureInfo.InvariantCulture),
        Before = before,
        After = Snapshot(broadcast),
    };

    private static string Snapshot(Broadcast broadcast) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["text"] = broadcast.Text,
        ["audience"] = JsonNode.Parse(broadcast.Audience)!["audience"]!.GetValue<string>(),
        ["status"] = StatusNames[broadcast.Status],
        ["recipient_count"] = broadcast.RecipientCount,
    });
}
