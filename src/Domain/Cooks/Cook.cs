using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Cooks;

/// <summary>A home cook: the tenant. Every cook-owned row points to one.</summary>
public sealed class Cook
{
    public long Id { get; set; }

    public long OwnerUserId { get; set; }

    public User Owner { get; set; } = null!;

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

    /// <summary>Delivery fee to a customer's personal address, whole so'm (a shared address has its own fee).</summary>
    public long DefaultDeliveryFee { get; set; }

    /// <summary>
    /// When the cook first saved <see cref="DefaultDeliveryFee"/> on purpose (0 = free delivery counts); null until then.
    /// The start checklist's delivery-fee step is done by this, not by the fee being above the default 0.
    /// </summary>
    public DateTimeOffset? DefaultDeliveryFeeSetAt { get; set; }

    /// <summary>Payment details shown to customers, raw JSON (jsonb).</summary>
    public string? PaymentDetails { get; set; }

    public bool CreditAllowed { get; set; }

    /// <summary>
    /// Tell the cook (platform bot) about every new customer order; false: only the deadline summary.
    /// </summary>
    public bool NotifyEachOrder { get; set; }

    /// <summary>Block (true) or only warn (false) when a customer exceeds the credit limit.</summary>
    public bool CreditBlock { get; set; }

    /// <summary>"Haftalik qarz eslatmasi" (step 10): Friday 16:00 reminders to customers with a debt. Off by default.</summary>
    public bool DebtRemindersEnabled { get; set; }

    public DateTimeOffset? LastActiveAt { get; set; }

    /// <summary>
    /// Telegram file id (of the platform bot) of the photo sent at registration; the bot's profile photo is set from
    /// it. Copying it to R2 (<see cref="PhotoKey"/>) comes in step 5.
    /// </summary>
    public string? PhotoFileId { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
