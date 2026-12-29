using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Preppa.Api.Addresses;
using Preppa.Api.Admin;
using Preppa.Api.Auth;
using Preppa.Api.Billing.Online;
using Preppa.Api.ClientErrors;
using Preppa.Api.Cooks;
using Preppa.Api.Courier;
using Preppa.Api.Customers;
using Preppa.Api.Deadlines;
using Preppa.Api.Http;
using Preppa.Api.Maps;
using Preppa.Api.Owner;
using Preppa.Api.Receipts;
using Preppa.Api.Store;
using Preppa.Api.Telegram;
using Preppa.Infrastructure;
using Preppa.Infrastructure.Persistence;

// Build-time check of the Docker image (native Skia library loads, a photo converts); no host, no settings.
if (args is ["check-images"])
{
    Console.WriteLine(Preppa.Infrastructure.Images.ImageSelfCheck.Run());
    return;
}

if (args is ["check-images", var imagePath])
{
    Console.WriteLine(Preppa.Infrastructure.Images.ImageSelfCheck.RunFile(imagePath));
    return;
}

// Deploy commands (deploy/update.sh): migrate, check-webhook. No web host, no Hangfire, no hosted services.
if (Preppa.Api.Cli.Cli.Handles(args))
{
    Environment.ExitCode = await Preppa.Api.Cli.Cli.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// A deploy gives the process ten seconds (Docker), and the web server waits for every open request, a photo over a slow
// line too. One after another, the workers would begin to stop only after it: at the kill, messages on their way would
// stay with the dead process for the whole lease and Hangfire's locks would be left behind.
builder.Services.Configure<HostOptions>(options => options.ServicesStopConcurrently = true);

// Errors go to Sentry when Sentry:Dsn is set (env Sentry__Dsn); without a DSN the SDK stays off.
builder.WebHost.UseSentry(options =>
{
    // Sentry 7 throws on a missing DSN and treats "" as disabled; no setting means disabled.
    options.Dsn ??= string.Empty;

    // Names and phones stay on the server in Uzbekistan: no request bodies, cookies, user data, visitor addresses or query strings.
    options.KeepPersonalDataHere();
});

builder.Services.AddInfrastructure();
builder.Services.AddPreppaAuth();
builder.Services.AddVisitorAddress();
builder.Services.AddPreppaRateLimits();
builder.Services.AddBotWebhooks();
builder.Services.AddOwnerAndAdmin();
builder.Services.AddPreppaJobs(builder.Configuration);
builder.Services.AddMaps();
builder.Services.AddStore();
builder.Services.AddCookReports();
builder.Services.AddCourier();
builder.Services.AddClientErrors();
builder.Services.AddOnlineBilling(builder.Configuration);

var app = builder.Build();

// Deploys apply pending migrations before the app starts serving (SPEC: "Migratsiyalar").
if (app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ApplyMigrationsOnStartup)
{
    await app.Services.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);
}

// First: everything below sees the visitor's address, and every answer gets its caching header.
app.UseForwardedHeaders();
app.UseNoStoreForApi();

// Unhandled exceptions become a ProblemDetails 500 without details (Sentry still captures them).
// Empty 4xx responses (401, 403, 404) get a generic ProblemDetails body: no failure reason.
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseStrictQuery();
app.UseCourierHeaders();
app.UsePayHeaders();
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
app.MapCookBonusEndpoints();
app.MapCookSetEndpoints();
app.MapCookAddressEndpoints();
app.MapCookMenuEndpoints();
app.MapCookOrderEndpoints();
app.MapCookCustomerEndpoints();
app.MapCookCustomerDebtEndpoints();
app.MapCookCustomerForgetEndpoints();
app.MapCookSettingsEndpoints();
app.MapCookSiteEndpoints();
app.MapCookTodayEndpoints();
app.MapCookDeliveryEndpoints();
app.MapCookReportEndpoints();
app.MapCookCourierEndpoints();
app.MapPhoneEndpoints();
app.MapLocationRequestEndpoints();
app.MapMapsEndpoints();
app.MapStoreEndpoints();
app.MapClientErrorEndpoints();
app.MapCourierEndpoints();
app.MapInvoicePayEndpoints();
app.MapWlcmWebhookEndpoint();
app.MapCustomerProfileEndpoints();
app.MapCustomerAddressEndpoints();
app.MapCustomerMenuEndpoints();
app.MapCustomerWebCartEndpoints();
app.MapCustomerOrderEndpoints();
app.MapCustomerForgetEndpoints();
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
app.MapAdminCookSiteEndpoints();
app.MapCookBotUnlinkEndpoints();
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
