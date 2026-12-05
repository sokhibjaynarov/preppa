using Oshpazim.Domain.Users;

namespace Oshpazim.Domain.Cooks;

/// <summary>A user's customer profile with one cook. Balances are kept per cook.</summary>
public sealed class CookCustomer : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>The standard address, preselected in the cart: one of the customer's personal addresses or a shared one.</summary>
    public long? DefaultAddressId { get; set; }

    /// <summary>Credit limit in whole so'm; null means no limit.</summary>
    public long? CreditLimit { get; set; }

    /// <summary>The deadline reminder ("Qabul tugashidan 15 daqiqa oldin eslatish"), off until the customer turns it on.</summary>
    public bool RemindersEnabled { get; set; }

    /// <summary>
    /// The cook's weekly debt reminder may reach this customer (step 15, D4): on by default, the customer turns it off in
    /// the Mini App profile. The statement the cook sends by hand is not affected.
    /// </summary>
    public bool DebtRemindersEnabled { get; set; } = true;

    /// <summary>Whether the cook's bot may message the customer (<c>requestWriteAccess</c>).</summary>
    public bool CanMessage { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
