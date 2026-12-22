using Preppa.Domain.Users;
using TelegramUser = Telegram.Bot.Types.User;

namespace Preppa.Api.Telegram.Platform;

/// <summary>
/// The platform bot for the platform's own people (step 8, <see cref="Owner.OwnerBot"/>): <c>/stats</c>, <c>/cook</c>,
/// <c>/errors</c>, <c>/trials</c>, and the <c>i_</c> link that makes someone an admin.
/// </summary>
public sealed class OwnerCommands(CookRegistration registration, Owner.OwnerBot ownerBot, PlatformAlerts alerts)
{
    /// <summary><c>/start i_&lt;token&gt;</c>: "you are an admin now", or that the link is not valid.</summary>
    public async Task AcceptInviteAsync(TelegramUser from, string token, Language language, CancellationToken cancellationToken)
    {
        var outcome = await registration.AcceptAdminInviteAsync(from, token, cancellationToken);
        await alerts.SendAsync(
            from.Id,
            language,
            outcome == AdminInviteOutcome.InvalidInvite ? "platform.invite_invalid" : "platform.admin_added",
            null,
            null,
            cancellationToken);
    }

    /// <summary>One of the owner mode's commands; false when the person is no admin, so nothing was said.</summary>
    public async Task<bool> TryAnswerAsync(TelegramUser from, string command, string payload, CancellationToken cancellationToken)
    {
        // Owner mode: only for admin_users; anyone else's text goes where any other text goes.
        if (await ownerBot.AdminAsync(from.Id, cancellationToken) is { } admin)
        {
            var reply = command switch
            {
                "/stats" => await ownerBot.StatsAsync(admin, cancellationToken),
                "/cook" => await ownerBot.CookAsync(admin, payload, cancellationToken),
                "/errors" => await ownerBot.ErrorsAsync(admin, cancellationToken),
                _ => await ownerBot.TrialsAsync(admin, cancellationToken),
            };
            foreach (var part in Deadlines.DeadlineSummary.Split(reply))
            {
                alerts.SendText(from.Id, part);
            }

            return true;
        }

        return false;
    }
}
