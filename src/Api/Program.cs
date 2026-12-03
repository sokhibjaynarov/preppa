using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Oshpazim.Infrastructure;
using Oshpazim.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure();

var app = builder.Build();

// Deploys apply pending migrations before the app starts serving (SPEC: "Migratsiyalar").
if (app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ApplyMigrationsOnStartup)
{
    await app.Services.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);
}

// Liveness: the process is up and serving requests. Dependencies are not checked,
// so a database outage does not make the orchestrator restart a healthy process.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });

// Readiness: every dependency tagged "ready" (PostgreSQL) is reachable.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(DependencyInjection.ReadinessTag),
});

await app.RunAsync();
