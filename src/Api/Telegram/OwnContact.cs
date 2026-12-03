using Oshpazim.Domain.Users;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace Oshpazim.Api.Telegram;

/// <summary>
/// A phone Telegram vouches for (SPEC "Mijoz profillari", 3rd step): a contact message in a private chat, sent right
/// now by the chat's user, whose <c>contact.user_id</c> is the sender. Used by the cook bots (customer phones) and
/// the platform bot (cook registration).
/// </summary>
public static class OwnContact
{
    /// <returns>Null with the E.164 phone in <paramref name="phone"/>, or why the contact does not count.</returns>
    public static string? Check(Message message, out string phone)
    {
        phone = "";
        if (message.Contact is not { } contact)
        {
            return "no contact";
        }

        if (message.Chat.Type != ChatType.Private)
        {
            return "not a private chat";
        }

        if (message.From is not { IsBot: false } from || message.Chat.Id != from.Id)
        {
            return "not sent by the user of this private chat";
        }

        // A forwarded message keeps the original contact, user_id included: a number someone shared long ago
        // may belong to another person now. Only a contact the user sends right now counts.
        if (message.ForwardOrigin is not null)
        {
            return "forwarded";
        }

        if (message.ViaBot is not null)
        {
            return "sent via an inline bot";
        }

        if (contact.UserId is not long contactUserId || contactUserId != from.Id)
        {
            return "not the sender's own contact";
        }

        // Telegram's phone_number is always international: never read nine digits as a local Uzbek number.
        if (!PhoneNumber.TryNormalizeInternational(contact.PhoneNumber, out var normalized) || normalized is null)
        {
            return "not a valid phone number";
        }

        phone = normalized;
        return null;
    }
}
