using System.Reflection;

namespace Oshpazim.Domain.Tests;

public sealed class LayeringTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "Oshpazim.Infrastructure",
        "Oshpazim.Api",
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "Telegram.Bot",
        "Hangfire",
    ];

    [Fact]
    public void Domain_DoesNotDependOnInfrastructureOrFrameworks()
    {
        var domain = Assembly.Load(new AssemblyName("Oshpazim.Domain"));

        var forbidden = domain.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        Assert.Empty(forbidden);
    }
}
