using System.Security.Claims;
using System.Text.Encodings.Web;
using DfE.GIAP.SharedTests.Postgres;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DfE.GIAP.Web.Tests.Features.Hangfire;

public sealed class HangfireDashboardTestFixture : IAsyncLifetime
{
    private readonly GiapPostgresFixture _postgres = new();
    private readonly CurrentDashboardTestUser _currentUser = new();
    private DashboardWebApplicationFactory? _factory;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        _factory = new DashboardWebApplicationFactory(_postgres.ConnectionString, _currentUser);
        Client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    public void SetCurrentUser(DashboardTestUser? user) => _currentUser.User = user;

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        _factory?.Dispose();
        await _postgres.DisposeAsync();
    }

    private sealed class DashboardWebApplicationFactory(string connectionString, CurrentDashboardTestUser currentUser)
        : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            // These values must be available while Program.cs registers services.
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:GiapDb"] = connectionString,
                    ["DsiOptions:CallbackPath"] = "/signin-oidc",
                    ["DsiOptions:SignedOutCallbackPath"] = "/signout-callback-oidc",
                    ["DsiOptions:MetadataAddress"] = "https://integrationtest.example/.well-known/openid-configuration",
                    ["AzureSearchConnectionOptions:EndpointUri"] = "https://localhost",
                    ["AzureSearchConnectionOptions:Credentials"] = "SEFSOFOIWSJFSO",
                    ["HangfireDashboard:AllowedEmails"] = "developer@example.com"
                }));

            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Local");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(currentUser);
                services.AddAuthentication(options => options.DefaultAuthenticateScheme = "DashboardTest")
                    .AddScheme<AuthenticationSchemeOptions, DashboardTestAuthenticationHandler>("DashboardTest", _ => { });
            });
        }
    }
}

public sealed record DashboardTestUser(string? Email, string? Role = null);

internal sealed class CurrentDashboardTestUser
{
    public DashboardTestUser? User { get; set; }
}

internal sealed class DashboardTestAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    CurrentDashboardTestUser currentUser) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        DashboardTestUser? user = currentUser.User;
        if (user is null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims = [new(ClaimTypes.NameIdentifier, "dashboard-test-user")];
        if (user.Email is not null) claims.Add(new Claim(ClaimTypes.Email, user.Email));
        if (user.Role is not null) claims.Add(new Claim(ClaimTypes.Role, user.Role));

        ClaimsPrincipal principal = new(new ClaimsIdentity(claims, Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
