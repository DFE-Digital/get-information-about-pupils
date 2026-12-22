using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DfE.GIAP.SharedTests.Postgres;
using DfE.GIAP.SharedTests.Runtime.TestDoubles;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DfE.GIAP.Web.Tests.Features.Hangfire;

public class HangfireDashboardEndpointTests : IClassFixture<GiapPostgresFixture>, IDisposable
{
    private static readonly string[] s_environmentVariables =
    [
        "ASPNETCORE_ENVIRONMENT",
        "DsiOptions__CallbackPath",
        "DsiOptions__SignedOutCallbackPath",
        "DsiOptions__MetadataAddress",
        "ConnectionStrings__GiapDb"
    ];

    private readonly Dictionary<string, string?> _originalEnvironmentVariables;
    private readonly WebApplicationFactory<Program> _factory;

    public HangfireDashboardEndpointTests(GiapPostgresFixture postgres)
    {
        _originalEnvironmentVariables = s_environmentVariables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Local");
        Environment.SetEnvironmentVariable("DsiOptions__CallbackPath", "/signin-oidc");
        Environment.SetEnvironmentVariable("DsiOptions__SignedOutCallbackPath", "/signout-callback-oidc");
        Environment.SetEnvironmentVariable("DsiOptions__MetadataAddress", "https://integrationtest.example/.well-known/openid-configuration");
        Environment.SetEnvironmentVariable("ConnectionStrings__GiapDb", postgres.ConnectionString);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.WithAzureSearchConnectionOptions();
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["HangfireDashboard:AllowedEmails"] = "developer@example.com"
                });
            });
            builder.ConfigureTestServices(services => services
                .AddAuthentication(options => options.DefaultAuthenticateScheme = "DashboardTest")
                .AddScheme<AuthenticationSchemeOptions, DashboardTestAuthenticationHandler>("DashboardTest", _ => { }));
        });
    }

    [Theory]
    [InlineData("developer@example.com", null, HttpStatusCode.OK)]
    [InlineData("other@example.com", null, HttpStatusCode.Forbidden)]
    [InlineData("admin@example.com", "GIAPAdmin", HttpStatusCode.Forbidden)]
    [InlineData(null, null, HttpStatusCode.Forbidden)]
    public async Task Dashboard_OnlyAllowsListedSignedInUser(string? email, string? role, HttpStatusCode expectedStatus)
    {
        using HttpClient client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using HttpRequestMessage request = new(HttpMethod.Get, "/_hangfire/");
        if (email is not null) request.Headers.Add("X-Test-Email", email);
        if (role is not null) request.Headers.Add("X-Test-Role", role);

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    public void Dispose()
    {
        _factory.Dispose();
        foreach (KeyValuePair<string, string?> variable in _originalEnvironmentVariables)
        {
            Environment.SetEnvironmentVariable(variable.Key, variable.Value);
        }

        GC.SuppressFinalize(this);
    }

    private sealed class DashboardTestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Email", out var email))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new(ClaimTypes.Email, email.ToString())];
            if (Request.Headers.TryGetValue("X-Test-Role", out var role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            ClaimsPrincipal principal = new(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
