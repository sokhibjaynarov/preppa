using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oshpazim.Api.Telegram;
using Oshpazim.Api.Tests.Billing;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Persistence.Tenancy;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14, Task 12: the owner edits the shared bot texts (<c>cook_id IS NULL</c>) and nothing else. Tests edit rows they
/// create under <c>test.edit.*</c> (both languages, as every shared text has), removed afterwards; the real
/// <c>bot.description</c> rows are only ever sent edits that must be refused.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class MessageTemplateEditTests(ApiPostgresFixture fixture) : IAsyncLifetime
{
    private const string Prefix = "test.edit.";

    private IServiceProvider Services => fixture.Services;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() =>
        await WithDbAsync(Services, async db =>
            await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name]).Where(row => row.Key.StartsWith(Prefix)).ExecuteDeleteAsync(CancellationToken.None));

    private async Task<HttpClient> OwnerAsync() => fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));

    private async Task<string> SeedAsync(string uz, string ru, long? cookId = null, string? key = null)
    {
        key ??= Prefix + Guid.NewGuid().ToString("N")[..8];
        await WithDbAsync(Services, async db =>
        {
            db.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Uz, Text = uz, CookId = cookId, CreatedAt = DateTimeOffset.UtcNow });
            db.MessageTemplates.Add(new MessageTemplate { Key = key, Lang = Language.Ru, Text = ru, CookId = cookId, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });
        return key;
    }

    private static Task<HttpResponseMessage> EditAsync(HttpClient client, string key, string lang, string text) =>
        client.PutAsJsonAsync("/api/admin/templates", new { key, lang, text }, Ct);

    private static async Task<string> TextAsync(IServiceProvider services, string key, Language lang) =>
        await WithDbAsync(services, async db => await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Key == key && row.Lang == lang && row.CookId == null).Select(row => row.Text).SingleAsync(Ct));

    [Fact]
    public async Task List_ReturnsSharedTextsOnly_FilteredByPrefixAndLang()
    {
        var cook = await CookAsync(Services, "Matnli oshpaz");
        var shared = await SeedAsync("Salom {name}", "Привет {name}");
        await SeedAsync("Oshpaz matni", "Текст повара", cook.CookId, shared + ".own");
        await SeedAsync("Boshqa", "Другой", key: Prefix + "other");
        using var owner = await OwnerAsync();

        var both = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={shared}", Ct))!["items"]!.AsArray();
        var ru = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={shared}&lang=ru", Ct))!["items"]!.AsArray();

        Assert.Equal([(shared, "ru"), (shared, "uz")], both.Select(item => (item!["key"]!.GetValue<string>(), item["lang"]!.GetValue<string>())).Order());
        Assert.DoesNotContain(both, item => item!["key"]!.GetValue<string>().EndsWith(".own", StringComparison.Ordinal));
        var only = Assert.Single(ru)!;
        Assert.Equal("Привет {name}", only["text"]!.GetValue<string>());
        Assert.Equal("ru", only["lang"]!.GetValue<string>());
    }

    [Fact]
    public async Task Template_Edit_UsedByBotTexts_AndAudited()
    {
        var key = await SeedAsync("Salom {name}, {total} so'm", "Привет {name}, {total}");
        using var owner = await OwnerAsync();
        async Task<string> BotTextAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BotTexts>()
                .GetAsync(key, Language.Uz, null, Ct, ("name", "Ali"), ("total", "5"));
        }

        Assert.Equal("Salom Ali, 5 so'm", await BotTextAsync());

        using var response = await EditAsync(owner, key, "uz", "Assalomu alaykum, {total} so'm {name}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Assalomu alaykum, 5 so'm Ali", await BotTextAsync());
        Assert.Equal("Привет {name}, {total}", await TextAsync(Services, key, Language.Ru));
        var audit = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .Where(entry => entry.Action == "template.update" && entry.EntityId == key + ":uz").SingleAsync(Ct));
        Assert.Equal(AuditActorType.Owner, audit.ActorType);
        Assert.Equal("message_templates", audit.Entity);
        Assert.Equal("Salom {name}, {total} so'm", JsonNode.Parse(audit.Before!)!["text"]!.GetValue<string>());
        Assert.Equal("Assalomu alaykum, {total} so'm {name}", JsonNode.Parse(audit.After!)!["text"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Salom {name}")]
    [InlineData("Salom {name}, {total}, {extra}")]
    [InlineData("Salom {title}, {total}")]
    [InlineData("Salom, jami")]
    public async Task Template_PlaceholderMismatch_400(string text)
    {
        var key = await SeedAsync("Salom {name}, {total}", "Привет {name}, {total}");
        using var owner = await OwnerAsync();

        using var response = await EditAsync(owner, key, "uz", text);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"text\"", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Salom {name}, {total}", await TextAsync(Services, key, Language.Uz));
    }

    [Theory]
    [InlineData("Bizning ofis {name}")]
    [InlineData("Bizning OFIS {name}")]
    [InlineData("Наш Офис {name}")]
    [InlineData("Our Office {name}")]
    public async Task Template_OfficeWord_400(string text)
    {
        var key = await SeedAsync("Salom {name}", "Привет {name}");
        using var owner = await OwnerAsync();

        using var response = await EditAsync(owner, key, "uz", text);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Salom {name}", await TextAsync(Services, key, Language.Uz));
    }

    [Fact]
    public async Task Template_EmptyOrTooLong_400()
    {
        var key = await SeedAsync("Salom", "Привет");
        using var owner = await OwnerAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await EditAsync(owner, key, "uz", "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EditAsync(owner, key, "uz", new string('a', 4097))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(owner, key, "uz", new string('a', 4096))).StatusCode);
    }

    [Theory]
    [InlineData("bot.description", BotProfileLimits.Description)]
    [InlineData("bot.short_description", BotProfileLimits.ShortDescription)]
    public async Task Template_BotDescription_Limit_400(string key, int limit)
    {
        using var owner = await OwnerAsync();
        var current = await TextAsync(Services, key, Language.Uz);
        var tooLong = current + new string('a', limit + 1);

        using var response = await EditAsync(owner, key, "uz", tooLong);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"text\"", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(current, await TextAsync(Services, key, Language.Uz));
    }

    [Theory]
    [InlineData("cmd.start", BotProfileLimits.CommandDescription)]
    [InlineData("bot.menu_button", BotProfileLimits.MenuButton)]
    public async Task Template_CommandDescription_Limit_400(string key, int limit)
    {
        using var owner = await OwnerAsync();
        var current = await TextAsync(Services, key, Language.Uz);
        var tooLong = new string('a', limit + 1);

        using var response = await EditAsync(owner, key, "uz", tooLong);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"text\"", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(current, await TextAsync(Services, key, Language.Uz));
    }

    [Fact]
    public async Task Template_UnknownKeyLangOrCookOwned_404()
    {
        var cook = await CookAsync(Services, "Faqat oshpazniki");
        var cookOnly = Prefix + "own-" + Guid.NewGuid().ToString("N")[..8];
        await SeedAsync("Oshpaz matni", "Текст повара", cook.CookId, cookOnly);
        var key = await SeedAsync("Salom", "Привет");
        using var owner = await OwnerAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(owner, Prefix + "missing", "uz", "Salom")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(owner, cookOnly, "uz", "Yangi")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EditAsync(owner, key, "fr", "Bonjour")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(owner, key, "en", "Hello")).StatusCode); // no English row
        Assert.Equal("Oshpaz matni", await WithDbAsync(Services, async db => await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Key == cookOnly && row.Lang == Language.Uz).Select(row => row.Text).SingleAsync(Ct)));
    }

    private const string CatalogKey = "cook.menu_post_failed.attempts";

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string key, string lang) =>
        client.PostAsJsonAsync("/api/admin/templates/reset", new { key, lang }, Ct);

    private static async Task RestoreAsync(IServiceProvider services, string key, Language lang)
    {
        Assert.True(DefaultTemplates.TryGet(key, lang, out var standard));
        await WithDbAsync(services, async db => await db.MessageTemplates.IgnoreQueryFilters([TenantFilter.Name])
            .Where(row => row.Key == key && row.Lang == lang && row.CookId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Text, standard), Ct));
    }

    [Fact]
    public async Task Reset_EditedText_BecomesCatalogText_AndAudited()
    {
        Assert.True(DefaultTemplates.TryGet(CatalogKey, Language.Uz, out var standard));
        using var owner = await OwnerAsync();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await EditAsync(owner, CatalogKey, "uz", "Yangi {group}")).StatusCode);

            using var response = await ResetAsync(owner, CatalogKey, "uz");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = (await response.Content.ReadFromJsonAsync<JsonObject>(Ct))!;
            Assert.Equal(standard, body["text"]!.GetValue<string>());
            Assert.Equal(standard, await TextAsync(Services, CatalogKey, Language.Uz));
            var audit = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
                .Where(entry => entry.Action == "template.reset" && entry.EntityId == CatalogKey + ":uz")
                .OrderByDescending(entry => entry.Id).FirstAsync(Ct));
            Assert.Equal(AuditActorType.Owner, audit.ActorType);
            Assert.Equal("message_templates", audit.Entity);
            Assert.Equal("Yangi {group}", JsonNode.Parse(audit.Before!)!["text"]!.GetValue<string>());
            Assert.Equal(standard, JsonNode.Parse(audit.After!)!["text"]!.GetValue<string>());
        }
        finally
        {
            await RestoreAsync(Services, CatalogKey, Language.Uz);
        }
    }

    /// <summary>Step 18: the English texts are listed, edited and reset like the others (<c>lang=en</c>).</summary>
    [Fact]
    public async Task English_ListEditReset()
    {
        Assert.True(DefaultTemplates.TryGet(CatalogKey, Language.En, out var standard));
        using var owner = await OwnerAsync();
        try
        {
            var listed = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={CatalogKey}&lang=en", Ct))!["items"]!.AsArray().Single()!;
            Assert.Equal("en", listed["lang"]!.GetValue<string>());
            Assert.Equal(standard, listed["text"]!.GetValue<string>());
            Assert.True(listed["isDefault"]!.GetValue<bool>());

            Assert.Equal(HttpStatusCode.OK, (await EditAsync(owner, CatalogKey, "en", "Post failed in {group}")).StatusCode);
            Assert.Equal("Post failed in {group}", await TextAsync(Services, CatalogKey, Language.En));
            Assert.Equal(HttpStatusCode.BadRequest, (await EditAsync(owner, CatalogKey, "en", "Post failed")).StatusCode); // {group} lost
            var audit = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
                .Where(entry => entry.Action == "template.update" && entry.EntityId == CatalogKey + ":en")
                .OrderByDescending(entry => entry.Id).FirstOrDefaultAsync(Ct));
            Assert.NotNull(audit);

            using var reset = await ResetAsync(owner, CatalogKey, "en");
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            Assert.Equal(standard, await TextAsync(Services, CatalogKey, Language.En));
        }
        finally
        {
            await RestoreAsync(Services, CatalogKey, Language.En);
        }
    }

    [Fact]
    public async Task Reset_AlreadyStandard_200_NoAudit()
    {
        using var owner = await OwnerAsync();
        await RestoreAsync(Services, CatalogKey, Language.Ru);
        var before = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(entry => entry.Action == "template.reset" && entry.EntityId == CatalogKey + ":ru", Ct));

        using var response = await ResetAsync(owner, CatalogKey, "ru");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await WithDbAsync(Services, async db => await db.AuditLog.IgnoreQueryFilters([TenantFilter.Name])
            .CountAsync(entry => entry.Action == "template.reset" && entry.EntityId == CatalogKey + ":ru", Ct));
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task Reset_KeyNotInCatalogOrTable_404_BadLang_400()
    {
        var key = await SeedAsync("Salom", "Привет");
        using var owner = await OwnerAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(owner, key, "uz")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(owner, Prefix + "missing", "uz")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(owner, CatalogKey, "fr")).StatusCode);
        Assert.Equal("Salom", await TextAsync(Services, key, Language.Uz));
    }

    [Fact]
    public async Task Reset_Support_403()
    {
        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));

        using var response = await ResetAsync(support, CatalogKey, "uz");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task List_ReportsDefaultTextAndIsDefault()
    {
        var custom = await SeedAsync("Salom", "Привет");
        using var owner = await OwnerAsync();
        try
        {
            Assert.True(DefaultTemplates.TryGet(CatalogKey, Language.Uz, out var standard));
            Assert.Equal(HttpStatusCode.OK, (await EditAsync(owner, CatalogKey, "uz", "Yangi {group}")).StatusCode);

            var edited = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={CatalogKey}&lang=uz", Ct))!["items"]!.AsArray().Single()!;
            var seeded = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={custom}&lang=uz", Ct))!["items"]!.AsArray().Single()!;

            Assert.Equal(standard, edited["defaultText"]!.GetValue<string>());
            Assert.False(edited["isDefault"]!.GetValue<bool>());
            Assert.Null(seeded["defaultText"]);
            Assert.False(seeded["isDefault"]!.GetValue<bool>());

            await ResetAsync(owner, CatalogKey, "uz");
            var reset = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/templates?prefix={CatalogKey}&lang=uz", Ct))!["items"]!.AsArray().Single()!;
            Assert.True(reset["isDefault"]!.GetValue<bool>());
        }
        finally
        {
            await RestoreAsync(Services, CatalogKey, Language.Uz);
        }
    }
}
