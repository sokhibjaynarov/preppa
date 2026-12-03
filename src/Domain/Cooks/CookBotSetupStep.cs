namespace Oshpazim.Domain.Cooks;

/// <summary>
/// The state of one set-up step of a cook bot (table <c>cook_bot_setup_steps</c>). A step not done is retried, with a
/// growing delay, until it succeeds; steps do not wait for each other. <see cref="CookBot.ProfileSyncedAt"/> is set
/// when every step is done.
/// </summary>
public sealed class CookBotSetupStep : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public long CookBotId { get; set; }

    public BotSetupStepKind Kind { get; set; }

    public DateTimeOffset? DoneAt { get; set; }

    /// <summary>Failed attempts since the step was last (re)opened.</summary>
    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>Telegram's error code and description of the last failure; never a token.</summary>
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
