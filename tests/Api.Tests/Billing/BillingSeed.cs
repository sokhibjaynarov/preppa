using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Tests.Seed;
using Preppa.Api.Tests.Telegram;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using Preppa.Domain.Users;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Tenancy;

namespace Preppa.Api.Tests.Billing;

/// <summary>
/// The billing test classes share the global billing settings (platform card, payment term): one collection, so they
/// run one after another (each sets what it needs first), still in parallel with the rest of the suite.
/// </summary>
[CollectionDefinition(Name)]
public sealed class BillingCollection
{
    public const string Name = "Billing settings";
}

/// <summary>Step 11 test helpers: cooks with a given status, plan, trial end and sign-up time; invoices; settings.</summary>
internal static class BillingSeed
{
    public const string Card = "8600 0000 0000 0000";

    /// <summary>The line under the card when invoices can be paid through apps (step 19c; on in every test host).</summary>
    public const string AppsLine = "\n\nYoki pastdagi ilovalardan biri orqali to'lang: to'lov o'zi qabul qilinadi.";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>2026-12-01 03:00 Tashkent: GenerateInvoices' run for November 2026.</summary>
    public static readonly DateTimeOffset FirstOfDecember = new(2026, 11, 30, 22, 0, 0, TimeSpan.Zero);

    public static async Task<SeededCook> CookAsync(
        IServiceProvider services,
        CookStatus status = CookStatus.Active,
        long? planId = null,
        DateTimeOffset? trialEndsAt = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? lastActiveAt = null,
        Language language = Language.Uz,
        string? name = null)
    {
        var cook = await ApiSeed.SeedCookAsync(services);
        await Owner.StatsSeed.WithDbAsync(services, async db =>
        {
            await db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Id == cook.CookId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.DisplayName, name ?? "Oshpaz " + cook.CookId)
                    .SetProperty(row => row.Status, status)
                    .SetProperty(row => row.PlanId, planId)
                    .SetProperty(row => row.TrialEndsAt, trialEndsAt ?? new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero))
                    .SetProperty(row => row.CreatedAt, createdAt ?? new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.Zero))
                    .SetProperty(row => row.LastActiveAt, lastActiveAt), Ct);
            return await db.Users.IgnoreQueryFilters().Where(user => user.Id == cook.OwnerUserId)
                .ExecuteUpdateAsync(set => set.SetProperty(user => user.Language, language), Ct);
        });
        return cook;
    }

    public static async Task<Invoice> InvoiceAsync(
        IServiceProvider services, long cookId, DateOnly periodStart, DateTimeOffset dueAt, long amount = 150_000,
        InvoiceStatus status = InvoiceStatus.Pending)
    {
        var invoice = new Invoice
        {
            CookId = cookId,
            PeriodStart = periodStart,
            PeriodEnd = periodStart.AddMonths(1),
            Amount = amount,
            MonthlyPrice = amount,
            DueAt = dueAt,
            Status = status,
            PaidAt = status == InvoiceStatus.Paid ? dueAt : null,
            Method = status == InvoiceStatus.Paid ? InvoicePaymentMethod.Card : null,
        };
        await Owner.StatsSeed.WithDbAsync(services, async db =>
        {
            db.Invoices.Add(invoice);
            return await db.SaveChangesAsync(Ct);
        });
        return invoice;
    }

    public static Task<List<Invoice>> InvoicesAsync(IServiceProvider services, long cookId) =>
        Owner.StatsSeed.WithDbAsync(services, db => db.Invoices.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
            .Where(invoice => invoice.CookId == cookId).OrderBy(invoice => invoice.PeriodStart).ToListAsync(Ct));

    public static Task<Cook> LoadCookAsync(IServiceProvider services, long cookId) =>
        Owner.StatsSeed.WithDbAsync(services, db => db.Cooks.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking().SingleAsync(cook => cook.Id == cookId, Ct));

    /// <summary>The platform card: set (fake number) or removed.</summary>
    public static Task<int> CardAsync(IServiceProvider services, bool set = true) =>
        Owner.StatsSeed.WithDbAsync(services, async db =>
        {
            if (set)
            {
                await BillingSettings.SetAsync(db, BillingSettings.PaymentDetailsKey, $$"""{"card_number":"{{Card}}","card_holder":"Preppa"}""", Ct);
                return 1;
            }

            return await db.Settings.Where(setting => setting.Key == BillingSettings.PaymentDetailsKey).ExecuteDeleteAsync(Ct);
        });

    public static Task<int> DueDaysAsync(IServiceProvider services, int? days) =>
        Owner.StatsSeed.WithDbAsync(services, async db =>
        {
            if (days is { } value)
            {
                await BillingSettings.SetAsync(db, BillingSettings.DueDaysKey, value.ToString(System.Globalization.CultureInfo.InvariantCulture), Ct);
                return 1;
            }

            return await db.Settings.Where(setting => setting.Key == BillingSettings.DueDaysKey).ExecuteDeleteAsync(Ct);
        });

    /// <summary>Texts the platform bot sent to the chat (after the outbox drained for it).</summary>
    public static async Task<List<string>> PlatformMessagesAsync(ApiPostgresFixture fixture, long chatId) =>
        [.. (await Outbox.MessagesAsync(fixture.Factory, TelegramUpdates.PlatformBotId(fixture.Services), chatId)).Select(call => call.Field("text") ?? "")];


    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, IServiceProvider services) =>
        (await response.Content.ReadFromJsonAsync<T>(Customers.CustomerApi.Json(services), Ct))!;
}
