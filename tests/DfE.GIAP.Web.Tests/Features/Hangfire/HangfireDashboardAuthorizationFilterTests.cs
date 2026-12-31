using System.Security.Claims;
using DfE.GIAP.Web.Features.Hangfire;
using Microsoft.Extensions.Configuration;

namespace DfE.GIAP.Web.Tests.Features.Hangfire;

public class HangfireDashboardAuthorizationFilterTests
{
    [Fact]
    public void AllowsAuthenticatedEmailInList()
    {
        // Arrange
        string[] allowedList = ["another@example.com", "Developer@Example.com"];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User("Developer@Example.com"));

        // Assert
        Assert.True(isAllowed);
    }

    [Fact]
    public void DeniesOtherAuthenticatedUser()
    {
        // Arrange
        string[] allowedList = ["developer@example.com"];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User("other@example.com"));

        // Assert
        Assert.False(isAllowed);
    }

    [Fact]
    public void DeniesGiapAdminWhoIsNotInList()
    {
        // Arrange
        string[] allowedList = ["developer@example.com"];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User("admin@example.com", role: "GIAPAdmin"));

        // Assert
        Assert.False(isAllowed);
    }

    [Fact]
    public void DeniesSignedOutUserEvenWhenEmailMatches()
    {
        // Arrange
        string[] allowedList = ["developer@example.com"];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User("developer@example.com", authenticated: false));

        // Assert
        Assert.False(isAllowed);
    }

    [Fact]
    public void DeniesUserWithoutEmail()
    {
        // Arrange
        string[] allowedList = ["developer@example.com"];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User(null));

        // Assert
        Assert.False(isAllowed);
    }

    [Fact]
    public void DeniesEveryoneWhenListIsMissing()
    {
        // Arrange
        HangfireDashboardAuthorizationFilter filter = CreateFilter();

        // Act
        bool isAllowed = filter.IsAllowed(User("developer@example.com"));

        // Assert
        Assert.False(isAllowed);
    }

    [Fact]
    public void DeniesEveryoneWhenListIsEmpty()
    {
        // Arrange
        string[] allowedList = [""];
        HangfireDashboardAuthorizationFilter filter = CreateFilter(allowedList);

        // Act
        bool isAllowed = filter.IsAllowed(User("developer@example.com"));

        // Assert
        Assert.False(isAllowed);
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
