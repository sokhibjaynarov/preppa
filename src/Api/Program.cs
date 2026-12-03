using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Oshpazim.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure();

var app = builder.Build();

// Liveness: the process is up and serving requests. Dependencies are not checked,
// so a database outage does not make the orchestrator restart a healthy process.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });

// Readiness: every dependency tagged "ready" (PostgreSQL) is reachable.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(DependencyInjection.ReadinessTag),
});

app.Run();
