using Preppa.Domain.Delivery;
using Preppa.Domain.Orders;

namespace Preppa.Domain.Tests.Delivery;

public sealed class CourierLinkRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NewToken_Is32Base64UrlCharacters_AndRandom()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => CourierLinkRules.NewToken()).ToList();
        Assert.All(tokens, token =>
        {
            Assert.Equal(CourierLinkRules.TokenLength, token.Length);
            Assert.Matches("^[A-Za-z0-9_-]{32}$", token);
        });
        Assert.Equal(tokens.Count, tokens.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa+")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void LooksLikeToken_RejectsWrongShapes(string token) => Assert.False(CourierLinkRules.LooksLikeToken(token));

    [Fact]
    public void LooksLikeToken_AcceptsANewToken() => Assert.True(CourierLinkRules.LooksLikeToken(CourierLinkRules.NewToken()));

    [Fact]
    public void Lifetime_Is24Hours() => Assert.Equal(TimeSpan.FromHours(24), CourierLinkRules.Lifetime);

    [Fact]
    public void State_ActiveUntilExpiry_ExpiredAtTheInstant_RevokedWins()
    {
        var link = new CourierLink { Token = "t", ExpiresAt = Now.AddHours(1) };
        Assert.Equal(CourierLinkState.Active, CourierLinkRules.State(link, Now));
        Assert.Equal(CourierLinkState.Expired, CourierLinkRules.State(link, Now.AddHours(1)));
        Assert.Equal(CourierLinkState.Expired, CourierLinkRules.State(link, Now.AddHours(2)));

        var revoked = new CourierLink { Token = null, RevokedAt = Now, ExpiresAt = Now.AddHours(1) };
        Assert.Equal(CourierLinkState.Revoked, CourierLinkRules.State(revoked, Now));
    }

    [Fact]
    public void State_ExpiredTokenRevokedByTheJob_IsExpired()
    {
        // CleanupExpiredLinks clears the token after expiry: the link still reads as expired, not as revoked by the cook.
        var link = new CourierLink { Token = null, RevokedAt = Now.AddHours(2), ExpiresAt = Now.AddHours(1) };
        Assert.Equal(CourierLinkState.Expired, CourierLinkRules.State(link, Now.AddHours(3)));
    }

    [Fact]
    public void CoversAddress_NullMeansAll()
    {
        Assert.True(CourierLinkRules.CoversAddress(new CourierLink { AddressIds = null }, 7));
        Assert.True(CourierLinkRules.CoversAddress(new CourierLink { AddressIds = [7, 9] }, 9));
        Assert.False(CourierLinkRules.CoversAddress(new CourierLink { AddressIds = [7, 9] }, 8));
    }

    [Fact]
    public void Overlaps_ExplicitSetsAndAll()
    {
        Assert.True(CourierLinkRules.Overlaps([1, 2], [2, 3]));
        Assert.False(CourierLinkRules.Overlaps([1, 2], [3]));
        Assert.True(CourierLinkRules.Overlaps(null, [3]));
        Assert.True(CourierLinkRules.Overlaps([3], null));
    }

    [Theory]
    [InlineData(OrderFulfillment.Delivery, OrderStatus.Preparing, 7L, true)]
    [InlineData(OrderFulfillment.Delivery, OrderStatus.Delivered, 7L, true)]
    [InlineData(OrderFulfillment.Delivery, OrderStatus.Cancelled, 7L, false)]
    [InlineData(OrderFulfillment.Taxi, OrderStatus.Preparing, 7L, false)]
    [InlineData(OrderFulfillment.Pickup, OrderStatus.Preparing, null, false)]
    public void GoesByCourier_OnlyALiveDeliveryToAnAddress(OrderFulfillment fulfillment, OrderStatus status, long? addressId, bool expected) =>
        Assert.Equal(expected, CourierLinkRules.GoesByCourier(new Order { Fulfillment = fulfillment, Status = status, AddressId = addressId }));

    [Theory]
    [InlineData(OrderStatus.Preparing, true)]
    [InlineData(OrderStatus.Accepted, false)]
    [InlineData(OrderStatus.OnTheWay, false)]
    [InlineData(OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void CanDepart_OnlyPreparing(OrderStatus status, bool expected) => Assert.Equal(expected, CourierLinkRules.CanDepart(status));

    [Theory]
    [InlineData(OrderStatus.Preparing, true)]
    [InlineData(OrderStatus.OnTheWay, true)]
    [InlineData(OrderStatus.Accepted, false)]
    [InlineData(OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void CanDeliver_PreparingOrOnTheWay(OrderStatus status, bool expected) => Assert.Equal(expected, CourierLinkRules.CanDeliver(status));

    [Theory]
    [InlineData(10_000, 10_000, true)]
    [InlineData(10_000, 1, true)]
    [InlineData(10_000, 10_001, false)]
    [InlineData(10_000, 0, false)]
    [InlineData(10_000, -5, false)]
    [InlineData(0, 1, false)]
    public void CashWithinRemaining(long remaining, long amount, bool expected) =>
        Assert.Equal(expected, CourierLinkRules.CashWithinRemaining(remaining, amount));

    [Theory]
    [InlineData(null, true)]
    [InlineData("Ali", true)]
    [InlineData("   ", true)]
    public void CourierName_UpTo60(string? name, bool ok) => Assert.Equal(ok, CourierLinkRules.ValidName(name));

    [Fact]
    public void CourierName_TooLong() => Assert.False(CourierLinkRules.ValidName(new string('a', CourierLinkRules.MaxNameLength + 1)));
}
