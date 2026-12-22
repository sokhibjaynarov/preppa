namespace Preppa.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations when the API starts (deploys do this).</summary>
    public bool ApplyMigrationsOnStartup { get; set; }

    /// <summary>
    /// Password of the restricted role the API logs in as in production. Only the <c>migrate</c> command reads it, to
    /// create or update the role; empty: it does not, and the API logs in as the owner.
    /// </summary>
    public string? AppPassword { get; set; }
}
