using Oshpazim.Domain.Menus;

namespace Oshpazim.Domain.Tests.Menus;

/// <summary>
/// Step 17 shared portion pool (SPEC "Setlar" → "Porsiya hisobi"): a set line takes its own row and every component's
/// row (listed or hidden alike), merged per row in id order; remaining and the sold-out reason follow the pool.
/// </summary>
public sealed class PortionPoolTests
{
    // Rows: 1 palov (hidden), 2 non (hidden), 3 achichuk (listed), 10 Tushlik set (palov + 2 non), 11 Salatli set (palov + achichuk).
    private static readonly MenuComposition Menu = new(
        new Dictionary<long, IReadOnlyList<SetComponent>>
        {
            [10] = [new SetComponent(DishId: 100, Qty: 1), new SetComponent(DishId: 200, Qty: 2)],
            [11] = [new SetComponent(DishId: 100, Qty: 1), new SetComponent(DishId: 300, Qty: 1)],
        },
        new Dictionary<long, long> { [100] = 1, [200] = 2, [300] = 3 });

    private static PoolRow Row(long id, long? dishId, int? limit = null, int sold = 0, bool soldOut = false, string? name = null) =>
        new(id, dishId, dishId is null ? id : null, limit, sold, soldOut, name ?? $"#{id}");

    [Fact]
    public void Expand_DishLine_IsItself()
    {
        Assert.Equal([(3L, 2)], PortionPool.Expand([(3, 2)], Menu));
    }

    [Fact]
    public void Expand_SetLine_TakesItsRowAndComponentsTimesTheirCount()
    {
        Assert.Equal([(1L, 3), (2L, 6), (10L, 3)], PortionPool.Expand([(10, 3)], Menu));
    }

    [Fact]
    public void Expand_SameDishAloneAndInSets_IsSummed_InIdOrder()
    {
        Assert.Equal([(1L, 4), (2L, 2), (3L, 3), (10L, 1), (11L, 2)], PortionPool.Expand([(11, 2), (3, 1), (10, 1), (1, 1)], Menu));
    }

    [Fact]
    public void Expand_Release_IsNegative_AndZeroDeltasDrop()
    {
        Assert.Equal([(1L, -1), (2L, -2), (10L, -1)], PortionPool.Expand([(10, -1)], Menu));
        Assert.Empty(PortionPool.Expand([(10, 1), (10, -1)], Menu));
    }

    [Fact]
    public void LinesOf_MapsAFailedRowBackToTheLinesThatTookIt()
    {
        var lines = new[] { (10L, 1), (11L, 1), (3L, 1) };

        Assert.Equal([10L, 11L], PortionPool.LinesTaking(1, lines, Menu)); // palov: both sets
        Assert.Equal([11L, 3L], PortionPool.LinesTaking(3, lines, Menu)); // achichuk: set B and the dish line
        Assert.Equal([10L], PortionPool.LinesTaking(10, lines, Menu));
    }

    [Fact]
    public void Remaining_Set_IsTheMinOfItsOwnAndEachPoolPerSet()
    {
        var rows = new[] { Row(1, 100, limit: 20, sold: 12), Row(2, 200, limit: 30, sold: 20), Row(3, 300), Row(10, null, limit: 50, sold: 1), Row(11, null) };

        Assert.Equal(new PoolState(5, false, null), PortionPool.State(10, rows, Menu)); // non: (30 − 20) / 2 = 5; palov 8; own 49
        Assert.Equal(new PoolState(8, false, null), PortionPool.State(11, rows, Menu)); // palov 8; achichuk unlimited
        Assert.Equal(new PoolState(8, false, null), PortionPool.State(1, rows, Menu));
    }

    [Fact]
    public void Remaining_AllUnlimited_IsNull()
    {
        var rows = new[] { Row(1, 100), Row(2, 200), Row(3, 300), Row(10, null), Row(11, null) };

        Assert.Equal(new PoolState(null, false, null), PortionPool.State(10, rows, Menu));
    }

    [Fact]
    public void SoldOut_ComponentMarkedOrTooFew_NamesTheDish()
    {
        var marked = new[] { Row(1, 100, soldOut: true, name: "Palov"), Row(2, 200), Row(3, 300), Row(10, null), Row(11, null) };
        var tooFew = new[] { Row(1, 100), Row(2, 200, limit: 5, sold: 4, name: "Non"), Row(3, 300), Row(10, null), Row(11, null) };

        Assert.Equal(new PoolState(0, true, "Palov"), PortionPool.State(10, marked, Menu));
        Assert.Equal(new PoolState(0, true, "Palov"), PortionPool.State(11, marked, Menu)); // both sets share the palov pool
        Assert.Equal(new PoolState(0, true, "Non"), PortionPool.State(10, tooFew, Menu)); // 1 non left, a set needs 2
        Assert.Equal(new PoolState(null, false, null), PortionPool.State(11, tooFew, Menu));
    }

    [Fact]
    public void SoldOut_SetItself_ReasonIsSet()
    {
        var marked = new[] { Row(1, 100), Row(2, 200), Row(3, 300), Row(10, null, soldOut: true), Row(11, null, limit: 3, sold: 3) };

        Assert.Equal(new PoolState(0, true, PortionPool.SetReason), PortionPool.State(10, marked, Menu));
        Assert.Equal(new PoolState(0, true, PortionPool.SetReason), PortionPool.State(11, marked, Menu));
    }

    [Fact]
    public void Dish_SoldOutAtItsLimitOrMark_HasNoReason()
    {
        var rows = new[] { Row(1, 100, limit: 3, sold: 3), Row(2, 200, soldOut: true), Row(3, 300), Row(10, null), Row(11, null) };

        Assert.Equal(new PoolState(0, true, null), PortionPool.State(1, rows, Menu));
        Assert.Equal(new PoolState(0, true, null), PortionPool.State(2, rows, Menu));
    }
}
