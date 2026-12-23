using Preppa.Domain.Users;

namespace Preppa.Domain.Cooks;

/// <summary>A home cook: the tenant. Every cook-owned row points to one.</summary>
public sealed class Cook
{
    public long Id { get; set; }

    /// <summary>
    /// The Telegram user who runs this cook. Null for a cook the platform owner made in the admin panel and has not
    /// handed over yet (docs/superpowers/specs/2026-12-10-cook-handover.md): no one is its cook, it has no trial
    /// running and is not billed.
    /// </summary>
    public long? OwnerUserId { get; set; }

    public User? Owner { get; set; }

    /// <summary>The panel and bot language of a cook with no owner (an owner's own language is on their user).</summary>
    public const Language LanguageWithoutOwner = Language.Uz;

    public required string DisplayName { get; set; }

    /// <summary>Cloudflare R2 object key of the photo.</summary>
    public string? PhotoKey { get; set; }

    public string? Phone { get; set; }

    public string? District { get; set; }

    public CookStatus Status { get; set; } = CookStatus.Trial;

    public DateTimeOffset? TrialEndsAt { get; set; }

    public long? PlanId { get; set; }

    /// <summary>Where the cook came from, e.g. <c>landing</c> from <c>start=src_landing</c>.</summary>
    public string? Source { get; set; }

    /// <summary>ISO weekdays (1 = Monday … 7 = Sunday). Default: Monday–Friday.</summary>
    public int[] WorkDays { get; set; } = [1, 2, 3, 4, 5];

    /// <summary>Default order deadline as Asia/Tashkent time of day.</summary>
    public TimeOnly? DefaultDeadline { get; set; }

    /// <summary>Default delivery window start, Asia/Tashkent time of day (prefills a new menu).</summary>
    public TimeOnly? DefaultDeliveryFrom { get; set; }

    /// <summary>Default delivery window end, Asia/Tashkent time of day.</summary>
    public TimeOnly? DefaultDeliveryTo { get; set; }

    /// <summary>Payment details shown to customers, raw JSON (jsonb).</summary>
    public string? PaymentDetails { get; set; }

    /// <summary>
    /// Tell the cook (platform bot) about every new customer order; false: only the deadline summary.
    /// </summary>
    public bool NotifyEachOrder { get; set; }

    public DateTimeOffset? LastActiveAt { get; set; }

    /// <summary>
    /// Telegram file id (of the platform bot) of the photo sent at registration; the bot's profile photo is set from
    /// it. Copying it to R2 (<see cref="PhotoKey"/>) comes in step 5.
    /// </summary>
    public string? PhotoFileId { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// The id of the panel's request that made this cook: the same request sent again answers this one instead of making a
    /// second. Null for a cook who registered in the bot.
    /// </summary>
    public Guid? ClientRequestId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
