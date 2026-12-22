using Preppa.Infrastructure.Persistence;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>What the platform bot says at each <see cref="RegistrationState"/>: the next question, or how the registration ended.</summary>
public sealed class RegistrationReplies(
    PreppaDbContext db, CookReplies cooks, HandoverReplies handover, PlatformAlerts alerts, BotTexts texts)
{
    public async Task ReplyAsync(TelegramUser from, RegistrationResult result, CancellationToken cancellationToken)
    {
        var language = await PlatformUsers.LanguageAsync(db, from, cancellationToken);
        switch (result.State)
        {
            case RegistrationState.Created or RegistrationState.Existing:
                await cooks.SendCookStatusAsync(from, result.CookId!.Value, result.State == RegistrationState.Created, cancellationToken);
                return;

            case RegistrationState.HandoverWelcome:
                await handover.SendWelcomeAsync(from, language, result.CookId!.Value, cancellationToken);
                return;

            case RegistrationState.HandedOver:
                await handover.SendHandedOverAsync(from, result.CookId!.Value, result.TrialDays, cancellationToken);
                return;

            case RegistrationState.HandoverInvalid:
                await handover.SendPlainAsync(from, language, "platform.handover_invalid", cancellationToken);
                return;

            case RegistrationState.HandoverHasCook:
                await handover.SendPlainAsync(from, language, "platform.handover_has_cook", cancellationToken);
                return;

            case RegistrationState.HandoverPhoneMismatch:
                await handover.SendPlainAsync(from, language, "platform.handover_phone_mismatch", cancellationToken);
                return;

            case RegistrationState.AskPhone or RegistrationState.PhoneInvalid:
                await alerts.SendAsync(
                    from.Id,
                    language,
                    result.State == RegistrationState.AskPhone ? "platform.ask_phone" : "platform.phone_invalid",
                    async (lang, ct) => new ReplyKeyboardMarkup(KeyboardButton.WithRequestContact(
                        await texts.GetAsync("platform.phone_button", lang, null, ct)))
                    {
                        ResizeKeyboard = true,
                        OneTimeKeyboard = true,
                    },
                    null,
                    cancellationToken);
                return;

            case RegistrationState.AskDistrict:
                // The phone is in: the contact keyboard goes away.
                await alerts.SendAsync(
                    from.Id, language, "platform.ask_district", (_, _) => Task.FromResult<ReplyMarkup?>(new ReplyKeyboardRemove()), null, cancellationToken);
                return;

            default:
                var key = result.State switch
                {
                    RegistrationState.AskName => "platform.ask_name",
                    RegistrationState.NameInvalid => "platform.name_invalid",
                    RegistrationState.DistrictInvalid => "platform.district_invalid",
                    RegistrationState.AskPhoto => "platform.ask_photo",
                    RegistrationState.PhotoInvalid => "platform.photo_invalid",
                    _ => "platform.invite_invalid",
                };
                await alerts.SendAsync(from.Id, language, key, null, null, cancellationToken);
                return;
        }
    }
}
