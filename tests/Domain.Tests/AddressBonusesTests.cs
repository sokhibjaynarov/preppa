using Oshpazim.Domain.Bonuses;

namespace Oshpazim.Domain.Tests;

/// <summary>SPEC "Bonuslar": the address threshold rules, applied once when the menu closes.</summary>
public sealed class AddressBonusesTests
{
    private const long ItPark = 1;
    private const long Bank = 2;

    private static BonusOrder Order(long id, long address = ItPark, long subtotal = 30_000, long fee = 5_000) =>
        new(id, address, subtotal, fee);

    private static List<BonusOrder> Orders(int count, long address = ItPark, long firstId = 1) =>
        Enumerable.Range(0, count).Select(i => Order(firstId + i, address)).ToList();

    private static BonusRuleInput FreeDelivery(long id, int threshold, long? address = null) =>
        new(id, address, BonusType.FreeDelivery, threshold, null, null);

    private static BonusRuleInput Discount(long id, int threshold, int percent, long? address = null) =>
        new(id, address, BonusType.Discount, threshold, percent, null);

    private static BonusRuleInput Gift(long id, int threshold, string text, long? address = null) =>
        new(id, address, BonusType.Gift, threshold, null, text);

    [Fact]
    public void ThresholdReached_EveryOrderOfTheAddressGetsFreeDelivery()
    {
        var result = AddressBonuses.Apply(Orders(10), [FreeDelivery(1, 10)]);

        Assert.Equal(10, result.Count);
        Assert.All(result, order =>
        {
            Assert.Equal(0, order.DeliveryFee);
            Assert.Equal(30_000, order.Total);
            var applied = Assert.Single(order.Applied);
            Assert.Equal((1L, BonusType.FreeDelivery, 5_000L), (applied.RuleId, applied.Type, applied.Amount));
        });
    }

    [Fact]
    public void OneBelowThreshold_NoBonus()
    {
        var result = AddressBonuses.Apply(Orders(9), [FreeDelivery(1, 10)]);

        Assert.All(result, order =>
        {
            Assert.Equal(5_000, order.DeliveryFee);
            Assert.Equal(35_000, order.Total);
            Assert.Empty(order.Applied);
        });
    }

    [Fact]
    public void AddressesCountSeparately()
    {
        var orders = Orders(10, ItPark).Concat(Orders(3, Bank, firstId: 100)).ToList();

        var result = AddressBonuses.Apply(orders, [FreeDelivery(1, 10)]);

        Assert.All(result.Where(order => order.OrderId < 100), order => Assert.Equal(0, order.DeliveryFee));
        Assert.All(result.Where(order => order.OrderId >= 100), order => Assert.Equal(5_000, order.DeliveryFee));
    }

    [Fact]
    public void SameType_OnlyTheHighestReachedThresholdApplies()
    {
        var result = AddressBonuses.Apply(Orders(20), [Discount(1, 10, 5), Discount(2, 20, 10), Discount(3, 30, 20)]);

        Assert.All(result, order =>
        {
            var applied = Assert.Single(order.Applied);
            Assert.Equal(2, applied.RuleId);
            Assert.Equal(3_000, order.Discount); // 10% of 30 000
            Assert.Equal(32_000, order.Total);
        });
    }

    [Fact]
    public void EqualThresholds_AddressRuleBeatsAllAddressRule()
    {
        var result = AddressBonuses.Apply(Orders(10), [Discount(1, 10, 20), Discount(2, 10, 5, address: ItPark)]);

        Assert.All(result, order => Assert.Equal(2, Assert.Single(order.Applied).RuleId));
    }

    [Fact]
    public void AnotherAddressesRule_DoesNotApply()
    {
        var result = AddressBonuses.Apply(Orders(10), [FreeDelivery(1, 1, address: Bank)]);

        Assert.All(result, order => Assert.Empty(order.Applied));
    }

    [Fact]
    public void DifferentTypes_AddUp()
    {
        var result = AddressBonuses.Apply(Orders(15), [FreeDelivery(1, 10), Discount(2, 15, 10), Gift(3, 15, "Kompot")]);

        Assert.All(result, order =>
        {
            Assert.Equal([BonusType.FreeDelivery, BonusType.Gift, BonusType.Discount], order.Applied.Select(bonus => bonus.Type));
            Assert.Equal((0L, 3_000L, 27_000L), (order.DeliveryFee, order.Discount, order.Total));
            Assert.Equal("Kompot", order.Applied[1].GiftText);
            Assert.Equal(0, order.Applied[1].Amount);
        });
    }

    [Fact]
    public void Discount_IsOnDishesOnlyAndRoundedDown()
    {
        var result = AddressBonuses.Apply([Order(1, subtotal: 33_333, fee: 5_000)], [Discount(1, 1, 5)]);

        var order = Assert.Single(result);
        Assert.Equal(1_666, order.Discount); // 5% of 33 333 = 1 666.65 → 1 666; the 5 000 fee is not discounted
        Assert.Equal(33_333 + 5_000 - 1_666, order.Total);
    }

    [Fact]
    public void FullDiscountAndFreeDelivery_TotalIsZero()
    {
        var result = AddressBonuses.Apply([Order(1)], [Discount(1, 1, 100), FreeDelivery(2, 1)]);

        Assert.Equal(0, Assert.Single(result).Total);
    }

    [Fact]
    public void NoOrders_NothingApplied() =>
        Assert.Empty(AddressBonuses.Apply([], [FreeDelivery(1, 0)]));

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Discount_OutOfRangePercent_Throws(int percent) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AddressBonuses.Discount(10_000, percent));

    [Fact]
    public void RuleValue_BrokenDiscount_Throws()
    {
        var rule = new BonusRule { Id = 7, Type = BonusType.Discount, Threshold = 1, Value = """{"percent": 0}""" };

        Assert.Throws<InvalidOperationException>(() => BonusRuleValue.ToInput(rule));
    }

    [Fact]
    public void RuleValue_GiftAndDiscount_AreRead()
    {
        Assert.Equal("Kompot", BonusRuleValue.ToInput(new BonusRule { Type = BonusType.Gift, Value = """{"text":"Kompot"}""" }).GiftText);
        Assert.Equal(5, BonusRuleValue.ToInput(new BonusRule { Type = BonusType.Discount, Value = """{"percent":5}""" }).DiscountPercent);
    }

    [Fact]
    public void PersonalAddressOrders_NeitherCountTowardsNorGetAThresholdBonus()
    {
        // SPEC "Bonus qoidalari": orders at a personal address do not count and get no threshold bonus.
        var personal = Enumerable.Range(1, 10).Select(i => Order(i, address: 100 + i) with { Shared = false }).ToList();
        var shared = Orders(9, firstId: 20);

        var result = AddressBonuses.Apply([.. personal, .. shared], [FreeDelivery(1, 10), FreeDelivery(2, 1)]);

        Assert.All(result.Where(order => order.OrderId < 20), order =>
        {
            Assert.Empty(order.Applied);
            Assert.Equal(5_000, order.DeliveryFee);
        });
        Assert.All(result.Where(order => order.OrderId >= 20), order => Assert.Equal(0, order.DeliveryFee));
    }
}
