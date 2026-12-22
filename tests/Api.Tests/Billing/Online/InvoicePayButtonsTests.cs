using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Api.Billing;
using Preppa.Api.Billing.Online;
using Preppa.Domain.Users;
using Preppa.Domain.Cooks;
using Preppa.Domain.Finance;
using static Preppa.Api.Tests.Billing.BillingSeed;
using static Preppa.Api.Tests.Owner.StatsSeed;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// Step 19c: the four "please pay" messages (invoice, reminder, overdue, past_due) carry one URL button per app and a
/// line saying so; "to'lov qabul qilindi" carries none. Without WLCM keys the messages are as before.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class InvoicePayButtonsTests(ApiPostgresFixture fixture)
{
    /// <summary>2026-12-10 09:00 Tashkent: TrialAndDueChecks' run.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);

    private const string AppsLine = "pastdagi ilovalardan";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Sent(string Text, IReadOnlyList<(string Text, string Url)>? Buttons);

    [Fact]
    public async Task Issued_HasAppButtonsAndAppsLine()
    {
        var invoice = await IssueAsync(fixture.Services);

        var sent = Assert.Single(await SentAsync(fixture.Services, invoice.OwnerTelegramId));

        Assert.Contains(AppsLine, sent.Text, StringComparison.Ordinal);
        Assert.Equal(Buttons(invoice.InvoiceId), sent.Buttons);
    }

    [Fact]
    public async Task Reminder_Overdue_PastDue_HaveAppButtons()
    {
        var (cook, late, due) = await OverdueCookAsync(fixture.Services);

        await fixture.Services.GetRequiredService<TrialAndDueChecks>().RunOnceAsync(Now, [cook.CookId], Ct);
        await RemindAsync(fixture.Services, due.Id);

        var sent = await SentAsync(fixture.Services, cook.OwnerTelegramId);
        Assert.Equal(3, sent.Count);
        Assert.Contains("to'lov kechikkan", sent[0].Text, StringComparison.Ordinal);
        Assert.Equal(Buttons(late.Id), sent[0].Buttons);
        Assert.Contains("muddati", sent[1].Text, StringComparison.Ordinal);
        Assert.Equal(Buttons(due.Id), sent[1].Buttons);
        Assert.Contains("eslatma", sent[2].Text, StringComparison.Ordinal);
        Assert.Equal(Buttons(due.Id), sent[2].Buttons);
        Assert.All(sent, message => Assert.Contains(AppsLine, message.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Paid_HasNoButtons()
    {
        await CardAsync(fixture.Services);
        var cook = await CookAsync(fixture.Services, lastActiveAt: Now);
        var invoice = await InvoiceAsync(fixture.Services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddDays(5));
        var admin = await SilentAdminAsync(fixture.Services, AdminRole.Owner);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<InvoiceActions>()
                .MarkPaidAsync(invoice.Id, InvoicePaymentMethod.Card, admin.UserId, Ct);
            Assert.Equal(InvoiceActionOutcome.Done, result.Outcome);
        }

        var sent = Assert.Single(await SentAsync(fixture.Services, cook.OwnerTelegramId));
        Assert.Contains("qabul qilindi", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(AppsLine, sent.Text, StringComparison.Ordinal);
        Assert.Null(sent.Buttons);
    }

    [Fact]
    public async Task Disabled_NoButtonsNoAppsLine()
    {
        await using var factory = new ApiFactory(
            fixture.ConnectionString,
            new Dictionary<string, string?> { ["Wlcm:ApiKey"] = "", ["Wlcm:ApiSecret"] = "", ["Wlcm:WebhookSecret"] = "" });
        var services = factory.Services;

        var issued = await IssueAsync(services);
        var (cook, _, due) = await OverdueCookAsync(services);
        await services.GetRequiredService<TrialAndDueChecks>().RunOnceAsync(Now, [cook.CookId], Ct);
        await RemindAsync(services, due.Id);

        var sent = (await SentAsync(services, issued.OwnerTelegramId)).Concat(await SentAsync(services, cook.OwnerTelegramId)).ToList();
        Assert.Equal(4, sent.Count);
        Assert.All(sent, message =>
        {
            Assert.Null(message.Buttons);
            Assert.DoesNotContain(AppsLine, message.Text, StringComparison.Ordinal);
            Assert.Contains("To'lov uchun karta: " + Card, message.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task SandboxKeysInProduction_OnlyListedCooksHaveButtons()
    {
        await CardAsync(fixture.Services);
        var plan = await PlanAsync(fixture.Services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var tester = await CookAsync(fixture.Services, CookStatus.Active, plan, lastActiveAt: Now);
        var (other, _, due) = await OverdueCookAsync(fixture.Services, plan);
        await using var factory = SandboxHost.Create(fixture.ConnectionString, tester.CookId.ToString());

        var firstOfJanuary = new DateTimeOffset(2026, 12, 31, 22, 0, 0, TimeSpan.Zero);
        await factory.Services.GetRequiredService<InvoiceGenerator>().RunAsync(firstOfJanuary, [tester.CookId, other.CookId], Ct);
        await factory.Services.GetRequiredService<TrialAndDueChecks>().RunOnceAsync(Now, [other.CookId], Ct);
        await RemindAsync(factory.Services, due.Id);

        var offered = Assert.Single(await SentAsync(fixture.Services, tester.OwnerTelegramId));
        Assert.Contains(AppsLine, offered.Text, StringComparison.Ordinal);
        Assert.Equal(Buttons(Assert.Single(await InvoicesAsync(fixture.Services, tester.CookId)).Id), offered.Buttons);

        // Every other cook's invoice, past_due, "muddati o'tdi" and reminder are as with the apps off: the card only.
        var plain = await SentAsync(fixture.Services, other.OwnerTelegramId);
        Assert.Equal(4, plain.Count);
        Assert.All(plain, message =>
        {
            Assert.Null(message.Buttons);
            Assert.DoesNotContain(AppsLine, message.Text, StringComparison.Ordinal);
            Assert.Contains("To'lov uchun karta: " + Card, message.Text, StringComparison.Ordinal);
        });
    }

    private IReadOnlyList<(string Text, string Url)> Buttons(long invoiceId)
    {
        var reference = fixture.Services.GetRequiredService<InvoicePayRefs>().Create(invoiceId);
        return [("Click", $"{ApiFactory.WebhookBaseUrl}/pay/{reference}/click"), ("Payme", $"{ApiFactory.WebhookBaseUrl}/pay/{reference}/payme")];
    }

    private sealed record Issued(long InvoiceId, long OwnerTelegramId);

    /// <summary>A November invoice issued by GenerateInvoices for a new cook.</summary>
    private static async Task<Issued> IssueAsync(IServiceProvider services)
    {
        await CardAsync(services);
        var plan = await PlanAsync(services, monthlyPrice: 150_000, perOrderPrice: 1_000);
        var cook = await CookAsync(services, CookStatus.Active, plan, lastActiveAt: Now);
        await services.GetRequiredService<InvoiceGenerator>().RunAsync(FirstOfDecember, [cook.CookId], Ct);
        return new Issued(Assert.Single(await InvoicesAsync(services, cook.CookId)).Id, cook.OwnerTelegramId);
    }

    /// <summary>A cook with an invoice 7 days past due (past_due) and one due an hour ago ("muddati o'tdi").</summary>
    private static async Task<(Seed.SeededCook Cook, Invoice Late, Invoice Due)> OverdueCookAsync(IServiceProvider services, long? planId = null)
    {
        await CardAsync(services);
        var cook = await CookAsync(services, planId: planId, lastActiveAt: Now);
        var late = await InvoiceAsync(services, cook.CookId, new DateOnly(2026, 10, 1), Now.AddDays(-7));
        var due = await InvoiceAsync(services, cook.CookId, new DateOnly(2026, 11, 1), Now.AddHours(-1));
        return (cook, late, due);
    }

    private static async Task RemindAsync(IServiceProvider services, long invoiceId)
    {
        var admin = await SilentAdminAsync(services, AdminRole.Owner);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<InvoiceActions>().RemindAsync(invoiceId, admin.UserId, Ct);
        Assert.Equal(InvoiceActionOutcome.Done, result.Outcome);
    }

    /// <summary>The messages queued for the chat, in order, as the outbox stores them (text and URL buttons).</summary>
    private static async Task<List<Sent>> SentAsync(IServiceProvider services, long chatId)
    {
        var payloads = await WithDbAsync(services, db => db.OutboxMessages
            .Where(message => message.ChatId == chatId && message.Payload != null)
            .OrderBy(message => message.Id)
            .Select(message => message.Payload!)
            .ToListAsync(Ct));
        return [.. payloads.Select(payload => JsonNode.Parse(payload)).Where(payload => payload!["text"] is not null).Select(payload => new Sent(
            payload!["text"]!.GetValue<string>(),
            payload["reply_markup"]?["inline_keyboard"]?.AsArray()
                .SelectMany(row => row!.AsArray())
                .Select(button => (button!["text"]!.GetValue<string>(), button["url"]!.GetValue<string>()))
                .ToList()))];
    }
}
