using System.Globalization;
using Preppa.Domain.Cooks;

namespace Preppa.Domain.Finance;

/// <summary>
/// Step 11 billing rules (SPEC "Oshpaz holatlari", "Background job'lar"; plan decisions 4–8, 12), pure: the jobs and
/// the admin API decide with these. Dates are Asia/Tashkent.
/// </summary>
public static class BillingRules
{
    /// <summary>Default payment term in days from the invoice's creation (<c>settings.invoice_due_days</c>, decision 5).</summary>
    public const int DefaultDueDays = 7;

    /// <summary>Longest payment term the settings accept.</summary>
    public const int MaxDueDays = 60;

    /// <summary>"past_due: Hisob-faktura muddatidan 7 kun o'tsa".</summary>
    public const int PastDueDays = 7;

    /// <summary>"churned: 30 kun faolsizlikdan keyin".</summary>
    public const int ChurnDays = 30;

    /// <summary>"Sinov 3 kundan keyin tugaydi".</summary>
    public const int TrialReminderDays = 3;

    /// <summary>Overdue reminders repeat every this many days ("bir marta, keyin haftada bir").</summary>
    public const int OverdueRepeatDays = 7;

    /// <summary>
    /// Whether the cook gets an invoice for <paramref name="period"/>: a plan, a working status (not suspended or
    /// churned), and a trial over before the month began (Tashkent date; without a trial date, signed up before it).
    /// A month that is even partly trial is free: no proration (decision 4).
    /// </summary>
    public static bool IsBillable(CookStatus status, long? planId, DateTimeOffset? trialEndsAt, DateTimeOffset createdAt, BillingPeriod period) =>
        planId is not null
        && status is CookStatus.Trial or CookStatus.Active or CookStatus.PastDue
        && TashkentTime.Today(trialEndsAt ?? createdAt) < period.Start;

    /// <summary>
    /// The last second of the Tashkent day <paramref name="dueDays"/> days after the invoice was made: the date the cook
    /// is shown ("To'lov muddati: 08.12.2026") is the whole day, overdue starts the next midnight.
    /// </summary>
    public static DateTimeOffset DueAt(DateTimeOffset generatedAt, int dueDays) =>
        TashkentTime.At(TashkentTime.Today(generatedAt).AddDays(dueDays + 1), TimeOnly.MinValue).AddSeconds(-1);

    /// <summary>
    /// "Muddati o'tgan": a pending invoice past its due time. The one definition behind the dashboard's overdue KPI, the
    /// receipts report's arrears and the invoices list's "overdue" (that one in SQL: <c>status = pending AND due_at &lt; now</c>).
    /// </summary>
    public static bool IsOverdue(DateTimeOffset dueAt, DateTimeOffset now) => dueAt < now;

    /// <summary>A pending invoice makes its cook past_due <see cref="PastDueDays"/> days after its due time.</summary>
    public static bool IsPastDue(DateTimeOffset dueAt, DateTimeOffset now) => now >= dueAt.AddDays(PastDueDays);

    /// <summary>
    /// The "muddati o'tdi" alert of a pending invoice for <paramref name="now"/>: none before the due time, then one per
    /// <see cref="OverdueRepeatDays"/> days (<c>invoice-overdue:&lt;id&gt;:&lt;n&gt;</c>, n = 0 on the due day).
    /// </summary>
    public static string? OverdueAlertKey(long invoiceId, DateTimeOffset dueAt, DateTimeOffset now) =>
        now < dueAt
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"invoice-overdue:{invoiceId}:{(long)((now - dueAt).TotalDays / OverdueRepeatDays)}");

    /// <summary>"Oxirgi faollik": the latest of the cook's last activity, last published menu and sign-up (decision 7).</summary>
    public static DateTimeOffset LastActivity(DateTimeOffset? lastActiveAt, DateTimeOffset? lastMenuPublishedAt, DateTimeOffset createdAt)
    {
        var latest = createdAt;
        if (lastActiveAt > latest)
        {
            latest = lastActiveAt.Value;
        }

        if (lastMenuPublishedAt > latest)
        {
            latest = lastMenuPublishedAt.Value;
        }

        return latest;
    }

    /// <param name="broughtBackAt">
    /// When an owner last made a churned or suspended cook work again: they get their 30 days from then. Not an activity of
    /// the cook's, so <see cref="LastActivity"/> does not know it.
    /// </param>
    public static bool IsChurned(DateTimeOffset lastActivity, DateTimeOffset? broughtBackAt, DateTimeOffset now) =>
        now >= (broughtBackAt > lastActivity ? broughtBackAt.Value : lastActivity).AddDays(ChurnDays);

    /// <summary>The trial ends within <see cref="TrialReminderDays"/> Tashkent days (today included).</summary>
    public static bool TrialEndingSoon(DateTimeOffset trialEndsAt, DateTimeOffset now) =>
        TashkentTime.Today(trialEndsAt).DayNumber - TashkentTime.Today(now).DayNumber is >= 0 and <= TrialReminderDays;

    /// <summary>One "sinov tugaydi" reminder per trial end date (an extended trial gets a new one, decision 12).</summary>
    public static string TrialEndingKey(long cookId, DateTimeOffset trialEndsAt) => $"trial-ending:{cookId}:{Day(trialEndsAt)}";

    /// <summary>One "sinov tugadi" owner alert per trial end date (decision 8).</summary>
    public static string TrialEndedKey(long cookId, DateTimeOffset trialEndsAt) => $"trial-ended:{cookId}:{Day(trialEndsAt)}";

    /// <summary>The owner's manual reminder: one per invoice and Tashkent day (decision 12).</summary>
    public static string ReminderKey(long invoiceId, DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"invoice-remind:{invoiceId}:{Day(now)}");

    private static string Day(DateTimeOffset instant) =>
        TashkentTime.Today(instant).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
