using Microsoft.EntityFrameworkCore;
using Oshpazim.Domain.Cooks;
using Oshpazim.Domain.Delivery;
using Oshpazim.Domain.Finance;
using Oshpazim.Domain.Menus;
using Oshpazim.Domain.Users;
using Oshpazim.Infrastructure.Tests.Tenancy;

namespace Oshpazim.Infrastructure.Tests.Orders;

/// <summary>
/// One cook with an address, delivery terms (fixed 5 000 so'm for every address, step 19), customers and an open menu:
/// plov 30 000 (portion limit given), salad 12 000 (no limit). Seeded through a context with no tenant.
/// </summary>
internal sealed class OrderSeed
{
    public static readonly DateTimeOffset Now = new(2026, 12, 3, 6, 0, 0, TimeSpan.Zero);

    public required long CookId { get; init; }

    public required long OwnerUserId { get; init; }

    public required long AddressId { get; init; }

    public required long MenuId { get; init; }

    public required long PlovItemId { get; init; }

    public required long SaladItemId { get; init; }

    public required DateTimeOffset DeadlineAt { get; init; }

    /// <summary>cook_customers ids.</summary>
    public required IReadOnlyList<long> Customers { get; init; }

    /// <summary>The customers' users ids, in the order of <see cref="Customers"/>.</summary>
    public required IReadOnlyList<long> CustomerUserIds { get; init; }

    public static async Task<OrderSeed> CreateAsync(
        PostgresFixture fixture,
        CancellationToken cancellationToken,
        int? plovLimit = 5,
        int customers = 1,
        MenuStatus status = MenuStatus.Open)
    {
        await using var db = fixture.CreateContext(cookId: null);

        var owner = CookGraph.NewUser("Malika");
        var users = Enumerable.Range(0, customers).Select(i => CookGraph.NewUser($"Mijoz {i}")).ToList();
        db.Users.Add(owner);
        db.Users.AddRange(users);
        await db.SaveChangesAsync(cancellationToken);

        var cook = new Cook
        {
            OwnerUserId = owner.Id,
            DisplayName = "Malika opa",
        };
        db.Cooks.Add(cook);
        await db.SaveChangesAsync(cancellationToken);

        var address = new Address { CookId = cook.Id, Name = "IT Park", Lat = 41.3111, Lng = 69.2797 };
        db.DeliveryTerms.Add(new DeliveryTerms { CookId = cook.Id, Mode = DeliveryMode.Fixed, FixedFee = 5_000 });
        var plov = new Dish { CookId = cook.Id, Name = "Plov", Category = DishCategory.SecondCourse, Price = 30_000 };
        var salad = new Dish { CookId = cook.Id, Name = "Salat", Category = DishCategory.Salad, Price = 12_000 };
        var deadline = Now.AddHours(3);
        var menu = new DailyMenu
        {
            CookId = cook.Id,
            Date = new DateOnly(2026, 12, 3),
            DeadlineAt = deadline,
            Status = status,
        };
        db.AddRange(address, plov, salad, menu);
        await db.SaveChangesAsync(cancellationToken);

        var plovItem = new DailyMenuItem
        {
            CookId = cook.Id, MenuId = menu.Id, DishId = plov.Id, Price = 30_000, PortionLimit = plovLimit,
        };
        var saladItem = new DailyMenuItem { CookId = cook.Id, MenuId = menu.Id, DishId = salad.Id, Price = 12_000 };
        var profiles = users.Select(user => new CookCustomer
        {
            CookId = cook.Id, UserId = user.Id, DefaultAddressId = address.Id,
        }).ToList();
        db.AddRange(plovItem, saladItem);
        db.AddRange(profiles);
        await db.SaveChangesAsync(cancellationToken);

        return new OrderSeed
        {
            CookId = cook.Id,
            OwnerUserId = owner.Id,
            AddressId = address.Id,
            MenuId = menu.Id,
            PlovItemId = plovItem.Id,
            SaladItemId = saladItem.Id,
            DeadlineAt = deadline,
            Customers = profiles.Select(profile => profile.Id).ToList(),
            CustomerUserIds = users.Select(user => user.Id).ToList(),
        };
    }

    /// <summary>A personal address of <paramref name="cookCustomerId"/>; no point when <paramref name="withPoint"/> is false.</summary>
    public static async Task<long> AddPersonalAddressAsync(
        PostgresFixture fixture, long cookId, long cookCustomerId, CancellationToken cancellationToken, bool withPoint = true, string name = "Uy")
    {
        await using var db = fixture.CreateContext(cookId: null);
        var address = new Address
        {
            CookId = cookId, Kind = AddressKind.Personal, CookCustomerId = cookCustomerId, Name = name,
            Lat = withPoint ? 41.2995 : null, Lng = withPoint ? 69.2401 : null,
            AddressText = "Chilonzor 9", Entrance = "2", Floor = "4", Apartment = "12", Landmark = "Korzinka yonida", Note = "Domofon 12",
        };
        db.Addresses.Add(address);
        await db.SaveChangesAsync(cancellationToken);
        return address.Id;
    }

    /// <summary>Another active shared address of the cook (not linked to any group).</summary>
    public static async Task<long> AddSharedAddressAsync(
        PostgresFixture fixture, long cookId, CancellationToken cancellationToken, string name = "Bank")
    {
        await using var db = fixture.CreateContext(cookId: null);
        var address = new Address
        {
            CookId = cookId, Name = name, Lat = 41.32, Lng = 69.25, ContactName = "Kotiba", ContactPhone = "+998901112233",
        };
        db.Addresses.Add(address);
        await db.SaveChangesAsync(cancellationToken);
        return address.Id;
    }

    /// <summary>Changes the cook's delivery terms (step 19), with no tenant.</summary>
    public static async Task SetTermsAsync(
        PostgresFixture fixture, long cookId, Action<DeliveryTerms> change, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(cookId: null);
        var terms = await db.DeliveryTerms.IgnoreQueryFilters().SingleOrDefaultAsync(row => row.CookId == cookId, cancellationToken);
        if (terms is null)
        {
            terms = new DeliveryTerms { CookId = cookId };
            db.DeliveryTerms.Add(terms);
        }

        change(terms);
        await db.SaveChangesAsync(cancellationToken);
    }

    public static async Task AddLedgerEntryAsync(
        PostgresFixture fixture, long cookId, long cookCustomerId, long amount, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext(cookId: null);
        db.LedgerEntries.Add(new LedgerEntry
        {
            CookId = cookId, CookCustomerId = cookCustomerId, Type = LedgerEntryType.Adjustment, Amount = amount,
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>A clock the test moves by hand.</summary>
internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
