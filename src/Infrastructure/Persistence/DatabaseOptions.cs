namespace Oshpazim.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations when the API starts (deploys do this).</summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
