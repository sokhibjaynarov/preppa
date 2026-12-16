namespace Preppa.Infrastructure.Backups;

/// <summary>
/// NightlyBackup and the deploy's backup (SPEC "Background job'lar" → NightlyBackup, "Production deploy"). Section
/// <c>Backup</c>. Without <see cref="AgeRecipient"/> backups are off (local and test stacks): the job does nothing and
/// the <c>backup</c> command fails.
/// </summary>
public sealed class BackupOptions
{
    public const string SectionName = "Backup";

    /// <summary>Where the encrypted dumps are written (production: the host's <c>/var/lib/preppa/backups</c>).</summary>
    public string Directory { get; set; } = "/backups";

    /// <summary>
    /// The owner's age public key (<c>age1…</c>). Only the recipient is on the server: the identity (private key) stays
    /// in the owner's password manager, so a stolen server cannot read its backups.
    /// </summary>
    public string AgeRecipient { get; set; } = string.Empty;

    /// <summary>Backups older than this many days are deleted; the newest one is always kept.</summary>
    public int RetentionDays { get; set; } = 7;

    public BackupMirrorOptions Mirror { get; set; } = new();

    public BackupOffsiteOptions Offsite { get; set; } = new();

    public string PgDumpPath { get; set; } = "pg_dump";

    public string AgePath { get; set; } = "age";

    public string RsyncPath { get; set; } = "rsync";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AgeRecipient);

    /// <summary>An age X25519 recipient: <c>age1</c> and 58 lowercase bech32 characters.</summary>
    public static bool IsAgeRecipient(string value) =>
        value.Length == 62
        && value.StartsWith("age1", StringComparison.Ordinal)
        && value.AsSpan(4).IndexOfAnyExcept("qpzry9x8gf2tvdw0s3jn54khce6mua7l") < 0;
}

/// <summary>
/// The second location (the owner's home server over Tailscale), off while <see cref="Target"/> is empty. Each new
/// nightly backup is copied with rsync over SSH; the home server's key is restricted with <c>rrsync -wo</c>
/// (write only), so this server cannot delete or read what is already there. The home server prunes its own copies.
/// </summary>
public sealed class BackupMirrorOptions
{
    /// <summary>rsync destination, e.g. <c>preppa-backup@100.64.0.7:</c> (a path under the rrsync root).</summary>
    public string Target { get; set; } = string.Empty;

    public string SshKeyFile { get; set; } = "/backup-mirror/id_ed25519";

    public string KnownHostsFile { get; set; } = "/backup-mirror/known_hosts";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Target);
}

/// <summary>
/// The off-site copy (owner 2026-12-16): each backup, nightly and pre-deploy, is uploaded to a private R2 bucket of
/// its own, with the R2 credentials of the photos (the token must include this bucket). Off while
/// <see cref="Bucket"/> is empty. The bucket's lifecycle rule (30 days) removes old copies.
/// </summary>
public sealed class BackupOffsiteOptions
{
    /// <summary>The private backups bucket, e.g. <c>preppa-backups</c> (compose <c>R2_BACKUP_BUCKET</c>).</summary>
    public string Bucket { get; set; } = string.Empty;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Bucket);
}
