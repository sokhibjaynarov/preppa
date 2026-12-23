using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Telegram.Bots;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// Updates of the platform bot (SPEC "Buyruqlar", "Oshpaz paneli" 1): <c>/start</c> with <c>c_</c> (cook invite),
/// <c>i_</c> (admin invite), <c>h_</c> (handover of an admin-made cook, its phone step and acceptance) or <c>src_</c>
/// (where the cook came from), "Men oshpazman", the registration steps (name,
/// phone contact, district, photo), <c>/help</c>, <c>managed_bot</c>, and the cook's <c>/today</c> and <c>/summary</c>
/// (step 7: everything for the cook comes from the platform bot), and the owner mode's <c>/stats</c>, <c>/cook</c>,
/// <c>/errors</c>, <c>/trials</c> for admins (step 8, <see cref="Owner.OwnerBot"/>), and <c>/language</c> with its
/// <c>lang:</c> buttons (<see cref="BotLanguage"/>). Every text goes in the user's saved language, Telegram's only for
/// someone not in <c>users</c> yet.
/// Every reply goes through the outbox, in the webhook's transaction.
/// This class tells the updates apart; what each is answered is in <see cref="PlatformWelcome"/>,
/// <see cref="RegistrationReplies"/>, <see cref="HandoverReplies"/>, <see cref="CookReplies"/> and
/// <see cref="OwnerCommands"/>.
/// </summary>
public sealed class PlatformUpdateHandler(
    PreppaDbContext db,
    CookRegistration registration,
    RegistrationReplies replies,
    PlatformWelcome welcome,
    CookReplies cooks,
    OwnerCommands owners,
    ManagedBotHandler managedBots,
    PlatformAlerts alerts,
    SupportContact support,
    FollowUpCalls followUps,
    PlatformBot platform,
    ILogger<PlatformUpdateHandler> logger)
{
    /// <summary>
    /// What an update needs from Telegram before its transaction: the platform bot's name, which "Botimni yaratish" and
    /// <c>/help</c> carry (known since the start, unless Telegram did not answer then), and a managed bot's token.
    /// </summary>
    /// <exception cref="BotCallFailedException">Telegram refused or did not answer; it delivers the update again.</exception>
    public async Task<PreparedManagedBot?> PrepareAsync(Update update, CancellationToken cancellationToken)
    {
        await platform.GetUsernameAsync(cancellationToken);
        return update.ManagedBot is { } managed ? await managedBots.PrepareAsync(managed, cancellationToken) : null;
    }

    /// <param name="prepared">The answer of <see cref="PrepareAsync"/>.</param>
    public async Task HandleAsync(Update update, PreparedManagedBot? prepared, CancellationToken cancellationToken)
    {
        switch (update)
        {
            case { ManagedBot: { } managed }:
                await managedBots.HandleAsync(managed, prepared, cancellationToken);
                break;

            case { Message: { From: { IsBot: false } from, Chat.Type: ChatType.Private } message }:
                await HandleMessageAsync(from, message, cancellationToken);
                break;

            case { CallbackQuery: { Data: { } data, From: { IsBot: false } from } query }:
                followUps.AnswerCallback(platform.Target, query.Id);
                if (BotLanguage.TryParse(data, out var picked, out var pickedSource))
                {
                    await welcome.PickLanguageAsync(from, picked, pickedSource is null ? null : PlatformWelcome.Source(pickedSource), cancellationToken);
                }
                else if (data.StartsWith(PlatformWelcome.RegisterCallbackPrefix, StringComparison.Ordinal))
                {
                    var result = await registration.StartAsync(from, PlatformWelcome.Source(data[PlatformWelcome.RegisterCallbackPrefix.Length..]), null, cancellationToken);
                    await replies.ReplyAsync(from, result, cancellationToken);
                }

                break;

            default:
                logger.LogDebug(
                    "Platform bot update {UpdateId} ignored: kind {Kind} is not handled.", update.Id, update.Type);
                break;
        }
    }

    private async Task HandleMessageAsync(TelegramUser from, Message message, CancellationToken cancellationToken)
    {
        if (message.Contact is not null)
        {
            await ReplyIfRegisteringAsync(from, await registration.ContactAsync(message, cancellationToken), cancellationToken);
            return;
        }

        if (message.Photo is [_, ..] sizes)
        {
            var largest = sizes.MaxBy(size => (long)size.Width * size.Height)!;
            await ReplyIfRegisteringAsync(from, await registration.PhotoAsync(from, largest.FileId, cancellationToken), cancellationToken);
            return;
        }

        if (message.Text is not { } text)
        {
            await ReplyIfRegisteringAsync(from, await registration.CurrentAsync(from, cancellationToken), cancellationToken);
            return;
        }

        var (command, payload) = ParseCommand(text);
        var language = await PlatformUsers.LanguageAsync(db, from, cancellationToken);
        switch (command)
        {
            case "/start" when payload.StartsWith("c_", StringComparison.Ordinal):
                await replies.ReplyAsync(from, await registration.StartAsync(from, null, payload[2..], cancellationToken), cancellationToken);
                return;

            case "/start" when payload.StartsWith("h_", StringComparison.Ordinal):
                await replies.ReplyAsync(from, await registration.StartHandoverAsync(from, payload[2..], cancellationToken), cancellationToken);
                return;

            case "/start" when payload.StartsWith("i_", StringComparison.Ordinal):
                await owners.AcceptInviteAsync(from, payload[2..], language, cancellationToken);
                return;

            case "/start":
                await welcome.StartAsync(from, payload, language, cancellationToken);
                return;

            case "/language":
                await welcome.AskLanguageAsync(from, language, source: null, cancellationToken);
                return;

            case "/today" or "/summary" when await cooks.TryAnswerAsync(from, command, cancellationToken):
                return;

            case "/stats" or "/cook" or "/errors" or "/trials" when await owners.TryAnswerAsync(from, command, payload, cancellationToken):
                return;

            case "/help":
                await alerts.SendAsync(
                    from.Id, language, "platform.help", null, null, cancellationToken, ("support", await support.GetAsync(cancellationToken)));
                return;

            default:
                // Also a command that is not this person's: a cook's or an admin's from anyone else.
                await ReplyIfRegisteringAsync(from, await registration.TextAsync(from, text, cancellationToken), cancellationToken);
                return;
        }
    }

    private async Task ReplyIfRegisteringAsync(TelegramUser from, RegistrationResult? result, CancellationToken cancellationToken)
    {
        if (result is null)
        {
            logger.LogDebug("Platform bot message from {TelegramId} ignored: no registration in progress.", from.Id);
            return;
        }

        await replies.ReplyAsync(from, result, cancellationToken);
    }

    /// <summary><c>/start payload</c> or <c>/start@bot payload</c> → (<c>/start</c>, <c>payload</c>).</summary>
    internal static (string Command, string Payload) ParseCommand(string text)
    {
        var trimmed = text.Trim();
        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        var command = space < 0 ? trimmed : trimmed[..space];
        var payload = space < 0 ? "" : trimmed[(space + 1)..].Trim();
        var at = command.IndexOf('@', StringComparison.Ordinal);
        return ((at < 0 ? command : command[..at]).ToLowerInvariant(), payload);
    }

    /// <summary>The bot a command names (<c>/start@bot payload</c> → <c>bot</c>); null for a plain <c>/start</c>.</summary>
    internal static string? AddressedBot(string? text)
    {
        var command = text?.Trim().Split(' ', 2)[0] ?? "";
        var at = command.IndexOf('@', StringComparison.Ordinal);
        return at < 0 ? null : command[(at + 1)..];
    }
}
