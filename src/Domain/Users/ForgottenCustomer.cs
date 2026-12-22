namespace Preppa.Domain.Users;

/// <summary>
/// What a cook still sees of a customer whose data was erased (SPEC "Boshqa qoidalar"): their orders stay, with every sum,
/// under a <see cref="User"/> row of this name with <see cref="User.DeletedAt"/> set and no Telegram id, username or phone.
/// </summary>
public static class ForgottenCustomer
{
    /// <summary>Where a text is required and nothing may be said: an erased address, the person's own old row.</summary>
    public const string Blank = "—";

    /// <summary>In the cook's language: only the cook's side ever reads it.</summary>
    public static string Name(Language language) => language switch
    {
        Language.Ru => "Удалённый клиент",
        Language.En => "Deleted customer",
        _ => "O'chirilgan mijoz",
    };
}
