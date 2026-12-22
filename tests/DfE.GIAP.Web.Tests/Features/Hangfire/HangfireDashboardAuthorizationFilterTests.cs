using System.Security.Claims;
using DfE.GIAP.Web.Features.Hangfire;
using Microsoft.Extensions.Configuration;

namespace DfE.GIAP.Web.Tests.Features.Hangfire;

public class HangfireDashboardAuthorizationFilterTests
{
    [Fact]
    public void AllowsAuthenticatedEmailInList()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("another@example.com, Developer@Example.com");

        Assert.True(filter.IsAllowed(User("Developer@Example.com")));
    }

    [Fact]
    public void DeniesOtherAuthenticatedUser()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("developer@example.com");

        Assert.False(filter.IsAllowed(User("other@example.com")));
    }

    [Fact]
    public void DeniesGiapAdminWhoIsNotInList()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("developer@example.com");

        Assert.False(filter.IsAllowed(User("admin@example.com", role: "GIAPAdmin")));
    }

    [Fact]
    public void DeniesSignedOutUserEvenWhenEmailMatches()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("developer@example.com");

        Assert.False(filter.IsAllowed(User("developer@example.com", authenticated: false)));
    }

    [Fact]
    public void DeniesUserWithoutEmail()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("developer@example.com");

        Assert.False(filter.IsAllowed(User(null)));
    }

    [Fact]
    public void DeniesEveryoneWhenListIsMissing()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter();

        Assert.False(filter.IsAllowed(User("developer@example.com")));
    }

    [Fact]
    public void DeniesEveryoneWhenListIsEmpty()
    {
        HangfireDashboardAuthorizationFilter filter = CreateFilter("");

        Assert.False(filter.IsAllowed(User("developer@example.com")));
    }

    private static HangfireDashboardAuthorizationFilter CreateFilter(params string[] emails)
    {
        Dictionary<string, string?> settings = emails.Length == 0
            ? []
            : new() { ["HangfireDashboard:AllowedEmails"] = string.Join(',', emails) };
        return new(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
    }

    private static ClaimsPrincipal User(string? email, bool authenticated = true, string? role = null)
    {
        List<Claim> claims = [];
        if (email is not null) claims.Add(new Claim(ClaimTypes.Email, email));
        if (role is not null) claims.Add(new Claim(ClaimTypes.Role, role));
        return new(new ClaimsIdentity(claims, authenticated ? "Test" : null));
    }
}
