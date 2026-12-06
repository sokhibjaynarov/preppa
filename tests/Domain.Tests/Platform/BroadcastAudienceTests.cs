using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Platform;

namespace Oshpazim.Domain.Tests.Platform;

public sealed class BroadcastAudienceTests
{
    [Theory]
    [InlineData(CookStatus.Trial, true)]
    [InlineData(CookStatus.Active, true)]
    [InlineData(CookStatus.PastDue, true)]
    [InlineData(CookStatus.Suspended, false)]
    [InlineData(CookStatus.Churned, false)]
    public void All_ExcludesSuspendedAndChurned(CookStatus status, bool included) =>
        Assert.Equal(included, BroadcastAudiences.Includes(BroadcastAudience.All, status, hasOverdueInvoice: false));

    [Theory]
    [InlineData(CookStatus.Active, true)]
    [InlineData(CookStatus.Trial, false)]
    [InlineData(CookStatus.PastDue, false)]
    [InlineData(CookStatus.Suspended, false)]
    [InlineData(CookStatus.Churned, false)]
    public void Active_OnlyActive(CookStatus status, bool included) =>
        Assert.Equal(included, BroadcastAudiences.Includes(BroadcastAudience.Active, status, hasOverdueInvoice: true));

    [Theory]
    [InlineData(CookStatus.Trial, true)]
    [InlineData(CookStatus.Active, false)]
    [InlineData(CookStatus.PastDue, false)]
    public void Trial_OnlyTrial(CookStatus status, bool included) =>
        Assert.Equal(included, BroadcastAudiences.Includes(BroadcastAudience.Trial, status, hasOverdueInvoice: false));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Debtor_NeedsAnOverdueInvoice(bool overdue, bool included) =>
        Assert.Equal(included, BroadcastAudiences.Includes(BroadcastAudience.Debtor, CookStatus.Active, overdue));

    [Fact]
    public void Statuses_MatchIncludes()
    {
        foreach (var audience in Enum.GetValues<BroadcastAudience>().Where(a => a != BroadcastAudience.Debtor))
        {
            foreach (var status in Enum.GetValues<CookStatus>())
            {
                Assert.Equal(
                    BroadcastAudiences.Statuses(audience)!.Contains(status),
                    BroadcastAudiences.Includes(audience, status, hasOverdueInvoice: false));
            }
        }

        Assert.Null(BroadcastAudiences.Statuses(BroadcastAudience.Debtor));
    }
}
