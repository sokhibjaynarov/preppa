using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Oshpazim.Api.Tests.Seed;
using Oshpazim.Domain.Platform;
using Oshpazim.Domain.Users;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14 follow-up: support sees no whole phone anywhere in an audit row: not in the reason, not inside a longer
/// text, not as a JSON number. Dates, amounts and ids stay as they are; the owner sees everything.
/// </summary>
public sealed class AuditSupportMaskingTests(ApiPostgresFixture fixture)
{
    private IServiceProvider Services => fixture.Services;

    [Fact]
    public async Task Support_GetsPhonesMaskedInReasonTextAndNumbers_OwnerSeesThem()
    {
        var cook = await CookAsync(Services, "Maskali oshpaz");
        var admin = await SilentAdminAsync(Services, AdminRole.Owner);
        var phone = ApiSeed.NextPhone(); // +99890NNNNNNN
        var d = phone[1..];
        var spaced = $"+{d[..3]} {d[3..5]} {d[5..8]} {d[8..10]} {d[10..]}";
        var local = $"{d[3..5]} {d[5..8]}-{d[8..10]}-{d[10..]}";
        var other = ApiSeed.NextPhone();
        await WithDbAsync(Services, async db =>
        {
            db.AuditLog.Add(new AuditLogEntry
            {
                ActorType = AuditActorType.Owner,
                ActorUserId = admin.UserId,
                CookId = cook.CookId,
                Action = "cook.block",
                Entity = "cooks",
                EntityId = cook.CookId.ToString(CultureInfo.InvariantCulture),
                Reason = $"Mijoz {spaced} dan shikoyat, 2026-12-05 kuni",
                Before = new JsonObject { ["status"] = "active" }.ToJsonString(),
                After = new JsonObject
                {
                    ["note"] = $"Qo'ng'iroq: {local}",
                    ["phone_number"] = long.Parse(other[1..], CultureInfo.InvariantCulture),
                    ["amount"] = 10_000_000,
                    ["date"] = "2026-12-05",
                    ["telegram_id"] = 7_000_000_123L,
                    ["ids"] = new JsonArray(1, 2, 3),
                }.ToJsonString(),
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        });

        using var support = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Support));
        var item = (await support.GetFromJsonAsync<JsonObject>($"/api/admin/audit?cookId={cook.CookId}&action=cook.block", Ct))!["items"]![0]!;
        var text = item.ToJsonString();
        foreach (var tail in new[] { phone, spaced, local, other[1..], d[3..] })
        {
            Assert.DoesNotContain(tail, text, StringComparison.Ordinal);
        }

        Assert.StartsWith("Mijoz +998 90 *** ** ", item["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith("dan shikoyat, 2026-12-05 kuni", item["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("Qo'ng'iroq: +998 90 *** ** ", item["after"]!["note"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("***", item["after"]!["phone_number"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(10_000_000, item["after"]!["amount"]!.GetValue<long>());
        Assert.Equal("2026-12-05", item["after"]!["date"]!.GetValue<string>());
        Assert.Equal(7_000_000_123L, item["after"]!["telegram_id"]!.GetValue<long>());
        Assert.Equal(3, item["after"]!["ids"]!.AsArray().Count);

        using var owner = fixture.CreateClient(await AdminTokenAsync(Services, AdminRole.Owner));
        var raw = (await owner.GetFromJsonAsync<JsonObject>($"/api/admin/audit?cookId={cook.CookId}&action=cook.block", Ct))!["items"]![0]!;
        Assert.Contains(spaced, raw["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(local, raw["after"]!["note"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(long.Parse(other[1..], CultureInfo.InvariantCulture), raw["after"]!["phone_number"]!.GetValue<long>());
    }
}
