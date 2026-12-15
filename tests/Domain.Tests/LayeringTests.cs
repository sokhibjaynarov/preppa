using System.Reflection;

namespace Preppa.Domain.Tests;

public sealed class LayeringTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "Preppa.Infrastructure",
        "Preppa.Api",
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "Telegram.Bot",
        "Hangfire",
    ];

    [Fact]
    public void Domain_DoesNotDependOnInfrastructureOrFrameworks()
    {
        var domain = Assembly.Load(new AssemblyName("Preppa.Domain"));

        var forbidden = domain.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        Assert.Empty(forbidden);
    }
}
