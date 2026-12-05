using Oshpazim.Domain.Finance;

namespace Oshpazim.Domain.Tests.Finance;

/// <summary>SPEC "Qarz (balans)": a payment by total amount settles orders oldest first (menu date, then id), the last one partly.</summary>
public sealed class PaymentAllocationTests
{
    private static readonly DateOnly Mon = new(2026, 11, 30);

    private static AllocationOrder O(long id, int day, long remaining) => new(id, Mon.AddDays(day), remaining);

    [Fact]
    public void PartOfOneOrder_LeavesItUnsettled()
    {
        var result = PaymentAllocation.Allocate([O(1, 0, 30_000)], 10_000);

        Assert.Equal([new Allocation(1, 10_000, Settles: false)], result);
    }

    [Fact]
    public void TwoWholeOrdersAndPartOfTheThird_OldestFirst()
    {
        var result = PaymentAllocation.Allocate([O(3, 2, 20_000), O(1, 0, 30_000), O(2, 1, 25_000)], 60_000);

        Assert.Equal(
            [new Allocation(1, 30_000, true), new Allocation(2, 25_000, true), new Allocation(3, 5_000, false)],
            result);
    }

    [Fact]
    public void ExactAmount_SettlesEverything()
    {
        var result = PaymentAllocation.Allocate([O(1, 0, 30_000), O(2, 1, 25_000)], 55_000);

        Assert.All(result, allocation => Assert.True(allocation.Settles));
        Assert.Equal(55_000, result.Sum(allocation => allocation.Amount));
    }

    [Fact]
    public void SameMenuDate_SmallerIdFirst()
    {
        var result = PaymentAllocation.Allocate([O(9, 0, 10_000), O(4, 0, 10_000)], 10_000);

        Assert.Equal([new Allocation(4, 10_000, true)], result);
    }

    [Fact]
    public void OrdersWithNothingLeft_AreSkipped()
    {
        var result = PaymentAllocation.Allocate([O(1, 0, 0), O(2, 1, -5_000), O(3, 2, 7_000)], 7_000);

        Assert.Equal([new Allocation(3, 7_000, true)], result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(55_001)]
    public void AmountNotPositiveOrOverWhatIsOwed_Throws(long amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PaymentAllocation.Allocate([O(1, 0, 30_000), O(2, 1, 25_000)], amount));

    [Fact]
    public void RandomSets_AllocateExactlyTheAmount_OldestFirst_NeverMoreThanOwed()
    {
        var random = new Random(20261205);
        for (var run = 0; run < 1000; run++)
        {
            var orders = Enumerable.Range(1, random.Next(1, 12))
                .Select(id => O(id, random.Next(0, 5), random.Next(0, 4) == 0 ? 0 : random.Next(1, 200) * 1_000L))
                .ToList();
            var owed = orders.Where(order => order.Remaining > 0).Sum(order => order.Remaining);
            if (owed == 0)
            {
                continue;
            }

            var amount = random.NextInt64(1, owed + 1);
            var result = PaymentAllocation.Allocate(orders, amount);

            Assert.Equal(amount, result.Sum(allocation => allocation.Amount));
            Assert.All(result, allocation => Assert.InRange(allocation.Amount, 1, orders.Single(order => order.OrderId == allocation.OrderId).Remaining));
            Assert.True(result.Take(result.Count - 1).All(allocation => allocation.Settles)); // only the last can be partial
            var sequence = result.Select(allocation => orders.Single(order => order.OrderId == allocation.OrderId)).ToList();
            Assert.Equal(sequence.OrderBy(order => order.MenuDate).ThenBy(order => order.OrderId), sequence);
        }
    }
}
