using DfE.GIAP.Core.Common;
using DfE.GIAP.Core.Common.DataSources;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Downloads;
using DfE.GIAP.Core.NewsArticles;
using DfE.GIAP.Core.PreparedDownloads;
using DfE.GIAP.Core.Users;
using DfE.GIAP.Web.Extensions.Startup;
using DfE.GIAP.Web.Features.Auth;
using DfE.GIAP.Web.Features.Hangfire;
using DfE.GIAP.Web.Features.Downloads.Services;
using DfE.GIAP.Web.Features.Logging.Middleware;
using DfE.GIAP.Web.Features.Logging.Sentry;
using DfE.GIAP.Web.Features.MyPupils;
using DfE.GIAP.Web.Features.Search;
using DfE.GIAP.Web.Helpers.HostEnvironment;
using DfE.GIAP.Web.Middleware;
using DfE.GIAP.Web.Shared.Serializer;
using DfE.GIAP.Web.Shared.Session;
using DfE.GIAP.Web.Shared.TempData;
using GovUk.Frontend.AspNetCore;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Load configuration
builder.Configuration
    .ConfigureSettings(builder.Environment.EnvironmentName, args);

ConfigurationManager configuration = builder.Configuration;

if (builder.Environment.IsProduction())
{
    string sentryDsn = configuration["Sentry:Dsn"];
    if (string.IsNullOrWhiteSpace(sentryDsn))
    {
        throw new InvalidOperationException("Sentry:Dsn must be configured in Production.");
    }

    builder.WebHost.UseSentry(dsn: sentryDsn);
    builder.Services.AddSingleton<Sentry.Extensibility.ISentryEventProcessor, RemoveRequestUrlEventProcessor>();
}

// Services configuration
builder.Services
    .AddAppSettings(configuration)
    .AddFeaturesSharedDependencies()
    .AddAspNetCoreSessionServices()
    .AddTempDataProvider()
    .AddJsonSerializer()
    .AddUserDependencies()
    .AddNewsArticleDependencies()
    .AddPrePreparedDownloadsDependencies()
    .AddDownloadDependencies(configuration)
    .AddScoped<IDownloadPupilPremiumPupilDataService, DownloadPupilPremiumPupilDataService>()
    .AddAuthDependencies(configuration)
    .AddMyPupils(configuration)
    .AddSearch(configuration);

builder.Services
    .AddRoutingConfiguration()
    .AddHstsConfiguration()
    .AddFormOptionsConfiguration()
    .AddApplicationInsightsTelemetry() // TODO: This would move to infrastructure, handle IHostingEnvironment within tests
    .AddAllServices()
    .AddWebProviders()
    .AddAuthConfiguration()
    .AddCookieAndSessionConfiguration();

IHealthChecksBuilder healthCheckBuilder = builder.Services.AddHealthChecks();

builder.Services.AddGovUkFrontend();

if (builder.Environment.IsLocal() || builder.Environment.IsK8s())
{
    string postgresConnectionString = builder.Configuration.GetConnectionString(GiapDbContext.ConnectionName) ??
        throw new InvalidOperationException($"Connection string '{GiapDbContext.ConnectionName}' not found.");

    builder.Services
        .AddGiapDbContext(postgresConnectionString)
        .AddDatabaseDeveloperPageExceptionFilter();

    healthCheckBuilder.AddNpgSql(postgresConnectionString);
}
else if (DataSourcesOptions.FromConfiguration(configuration).UsesPostgres)
{
    throw new InvalidOperationException(
        $"A {DataSourcesOptions.SectionName} setting is Postgres, but there's no Postgres database in this environment.");
}

if (builder.Environment.IsLocal())
{
    // Watches Styles/*.scss and recompiles wwwroot/css/app.css while the app is running.
    builder.Services.AddSassCompiler();
}

if (builder.Environment.IsLocal() || builder.Environment.IsK8s())
{
    // Storage for the Hangfire dashboard only; jobs are processed by the Worker, so no server is added here.
    // The schema name must match the one used by the Worker.
    builder.Services.AddHangfire(hangfireConfiguration => hangfireConfiguration
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(
            options => options.UseNpgsqlConnection(builder.Configuration.GetConnectionString(GiapDbContext.ConnectionName)),
            new PostgreSqlStorageOptions { SchemaName = "hangfire" }));
}

if (builder.Environment.IsK8s())
{
    // Azure App Service persists data protection keys automatically; in Kubernetes they must be
    // shared across pods and survive restarts, so store them in the database.
    builder.Services.AddDataProtection()
        .PersistKeysToDbContext<GiapDbContext>();

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.All;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

WebApplication app = builder.Build();

if (app.Environment.IsK8s())
{
    app.UseForwardedHeaders();
}

// Error handling
if (app.Environment.IsLocal())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Exception");
}

app.UseHsts();

// Middleware pipeline
// Let Hangfire return its own 401/403 responses instead of re-executing the app's error route.
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/_hangfire"),
    branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));
app.UseHttpsRedirection();
app.UseGovUkFrontend();
app.UseStaticFiles();
app.UseCookiePolicy();
app.UseSession();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsLocal() || app.Environment.IsK8s())
{
    // Registered ahead of the consent check and security headers so the dashboard isn't redirected to the consent
    // page and its scripts aren't blocked by the CSP.
    app.UseHangfireDashboard("/_hangfire", new DashboardOptions
    {
        Authorization = [new HangfireDashboardAuthorizationFilter(configuration)]
    });
}

app.UseConsentCheck();
app.UseSecurityHeadersMiddleware(configuration);
app.UseMiddleware<SessionCorrelationIdMiddleware>();

// Endpoint configuration
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapHealthChecks("/status").WithMetadata(new AllowWithoutConsentAttribute());

app.Run();
