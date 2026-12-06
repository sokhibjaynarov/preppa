using Microsoft.EntityFrameworkCore;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Billing;
using Oshpazim.Api.Tests.Billing;
using static Oshpazim.Api.Tests.Owner.StatsSeed;

namespace Oshpazim.Api.Tests.Owner;

/// <summary>
/// Step 14 follow-up: a stored <c>trial_days</c> above today's 90-day limit (step 11 allowed up to 365) is read as 90,
/// not silently as the 14-day default; a damaged value still falls back to 14.
/// </summary>
[Collection(BillingCollection.Name)]
public sealed class TrialDaysClampTests(ApiPostgresFixture fixture)
{
    [Theory]
    [InlineData("120", 90)]
    [InlineData("365", 90)]
    [InlineData("90", 90)]
    [InlineData("30", 30)]
    [InlineData("0", 14)]
    [InlineData("\"abc\"", 14)]
    public async Task StoredTrialDays_ReadClamped(string stored, int expected)
    {
        var services = fixture.Services;
        var saved = await WithDbAsync(services, db => db.Settings.AsNoTracking().Where(s => s.Key == PlatformSettings.TrialDaysKey).Select(s => s.Value).SingleOrDefaultAsync(Ct));
        try
        {
            await WithDbAsync(services, async db => await BillingSettings.SetAsync(db, PlatformSettings.TrialDaysKey, stored, Ct));
            Assert.Equal(expected, await WithDbAsync(services, db => PlatformSettings.TrialDaysAsync(db, Ct)));
        }
        finally
        {
            await WithDbAsync(services, async db =>
            {
                if (saved is null)
                {
                    await db.Settings.Where(s => s.Key == PlatformSettings.TrialDaysKey).ExecuteDeleteAsync(CancellationToken.None);
                }
                else
                {
                    await BillingSettings.SetAsync(db, PlatformSettings.TrialDaysKey, saved, CancellationToken.None);
                }
            });
        }
    }
}
