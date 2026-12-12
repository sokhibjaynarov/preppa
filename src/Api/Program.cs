using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Oshpazim.Api.Addresses;
using Oshpazim.Api.Admin;
using Oshpazim.Api.Auth;
using Oshpazim.Api.Cooks;
using Oshpazim.Api.Courier;
using Oshpazim.Api.Customers;
using Oshpazim.Api.Deadlines;
using Oshpazim.Api.Maps;
using Oshpazim.Api.Owner;
using Oshpazim.Api.Receipts;
using Oshpazim.Api.Telegram;
using Oshpazim.Infrastructure;
using Oshpazim.Infrastructure.Persistence;

// Build-time check of the Docker image (native Skia library loads, a photo converts); no host, no settings.
if (args is ["check-images"])
{
    Console.WriteLine(Oshpazim.Infrastructure.Images.ImageSelfCheck.Run());
    return;
}

if (args is ["check-images", var imagePath])
{
    Console.WriteLine(Oshpazim.Infrastructure.Images.ImageSelfCheck.RunFile(imagePath));
    return;
}

// Deploy commands (deploy/update.sh): migrate, check-webhook. No web host, no Hangfire, no hosted services.
if (Oshpazim.Api.Cli.Cli.Handles(args))
{
    Environment.ExitCode = await Oshpazim.Api.Cli.Cli.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Errors go to Sentry when Sentry:Dsn is set (env Sentry__Dsn); without a DSN the SDK stays off.
builder.WebHost.UseSentry(options =>
{
    // Sentry 7 throws on a missing DSN and treats "" as disabled; no setting means disabled.
    options.Dsn ??= string.Empty;

    // Names and phones stay on the server in Uzbekistan: no request bodies, cookies or user data.
    options.SendDefaultPii = false;
});

builder.Services.AddInfrastructure();
builder.Services.AddOshpazimAuth();
builder.Services.AddOshpazimRateLimits();
builder.Services.AddBotWebhooks();
builder.Services.AddOwnerAndAdmin();
builder.Services.AddOshpazimJobs(builder.Configuration);
builder.Services.AddMaps();
builder.Services.AddCookReports();
builder.Services.AddCourier();

var app = builder.Build();

// Deploys apply pending migrations before the app starts serving (SPEC: "Migratsiyalar").
if (app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ApplyMigrationsOnStartup)
{
    await app.Services.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);
}

// Unhandled exceptions become a ProblemDetails 500 without details (Sentry still captures them).
// Empty 4xx responses (401, 403, 404) get a generic ProblemDetails body: no failure reason.
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCourierHeaders();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Owner only, by its own cookie (POST /api/admin/hangfire-session), not by a bearer token.
app.MapOwnerHangfireDashboard();

// Liveness: the process is up and serving requests. Dependencies are not checked,
// so a database outage does not make the orchestrator restart a healthy process.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

// Readiness: every dependency tagged "ready" (PostgreSQL) is reachable.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(DependencyInjection.ReadinessTag),
}).AllowAnonymous();

app.MapMeEndpoint();
app.MapMiniAppAuthEndpoints();
app.MapImpersonationAuthEndpoints();
app.MapAdminAuthEndpoints();
app.MapCookReadEndpoints();
app.MapCookGroupEndpoints();
app.MapCookGroupLinkEndpoints();
app.MapCookBotProfileEndpoints();
app.MapCookDishEndpoints();
app.MapCookSetEndpoints();
app.MapCookAddressEndpoints();
app.MapCookMenuEndpoints();
app.MapCookOrderEndpoints();
app.MapCookCustomerEndpoints();
app.MapCookCustomerDebtEndpoints();
app.MapCookSettingsEndpoints();
app.MapCookTodayEndpoints();
app.MapCookDeliveryEndpoints();
app.MapCookReportEndpoints();
app.MapCookCourierEndpoints();
app.MapPhoneEndpoints();
app.MapLocationRequestEndpoints();
app.MapMapsEndpoints();
app.MapCourierEndpoints();
app.MapCustomerProfileEndpoints();
app.MapCustomerAddressEndpoints();
app.MapCustomerMenuEndpoints();
app.MapCustomerOrderEndpoints();
app.MapReceiptEndpoints();
app.MapBotWebhookEndpoints();
app.MapInvoiceEndpoints();
app.MapInviteEndpoints();
app.MapCookHandoverEndpoints();
app.MapAdminDashboardEndpoints();
app.MapAdminCookEndpoints();
app.MapImpersonationEndpoints();
app.MapCookBlockEndpoints();
app.MapCookReleaseOwnerEndpoints();
app.MapAdminCookBotEndpoints();
app.MapAdminCookAddressEndpoints();
app.MapPlanEndpoints();
app.MapBillingSettingsEndpoints();
app.MapBillingReportEndpoints();
app.MapBotErrorEndpoints();
app.MapMonitoringEndpoints();
app.MapAuditEndpoints();
app.MapAdminOrderEndpoints();
app.MapBroadcastEndpoints();
app.MapPlatformSettingsEndpoints();
app.MapAdminUserEndpoints();
app.MapMessageTemplateEndpoints();
app.MapHangfireSessionEndpoint();

await app.RunAsync();
