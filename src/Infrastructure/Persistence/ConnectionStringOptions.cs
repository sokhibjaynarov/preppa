namespace Oshpazim.Infrastructure.Persistence;

public sealed class ConnectionStringOptions
{
    public const string SectionName = "ConnectionStrings";

    public string Postgres { get; set; } = string.Empty;
}
