namespace Preppa.Domain.Cooks;

/// <summary>
/// A cook's public site, <c>&lt;slug&gt;.preppa.uz</c> (21-qadam, docs/superpowers/specs/2026-12-29-cook-site.md): 1:1 with the
/// cook. Everything here is public while the site is on.
/// </summary>
public sealed class CookSite : ICookOwned
{
    public const int MaxAbout = 200;

    /// <summary>A new name at most once in this many days: the old link is already in people's chats and profiles.</summary>
    public const int SlugChangeDays = 30;

    public long Id { get; set; }

    public long CookId { get; set; }

    /// <summary>The name in the address (<see cref="SiteSlug"/>), unique over all cooks and their old names.</summary>
    public required string Slug { get; set; }

    /// <summary>Off until the cook turns it on: an open site is on the open internet.</summary>
    public bool Enabled { get; set; }

    /// <summary>A few words about the kitchen; plain text.</summary>
    public string? About { get; set; }

    /// <summary>Only the username (<see cref="InstagramName"/>): the server makes the link.</summary>
    public string? Instagram { get; set; }

    public SiteAccent Accent { get; set; } = SiteAccent.Berry;

    /// <summary>When the name was last changed; null for the first one, which may be changed at once.</summary>
    public DateTimeOffset? SlugChangedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the name may be changed again; null: now.</summary>
    public DateTimeOffset? SlugLockedUntil(DateTimeOffset now) =>
        SlugChangedAt?.AddDays(SlugChangeDays) is { } until && until > now ? until : null;
}

/// <summary>A name a cook's site had before: it stays theirs, no other cook ever gets it.</summary>
public sealed class CookSiteOldSlug : ICookOwned
{
    public long Id { get; set; }

    public long CookId { get; set; }

    public required string Slug { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
