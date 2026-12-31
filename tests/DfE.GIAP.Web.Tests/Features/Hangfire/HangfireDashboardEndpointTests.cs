using System.Net;

namespace DfE.GIAP.Web.Tests.Features.Hangfire;

public class HangfireDashboardEndpointTests(HangfireDashboardTestFixture fixture) : IClassFixture<HangfireDashboardTestFixture>
{
    [Theory]
    [InlineData("developer@example.com", null, true, HttpStatusCode.OK)]
    [InlineData("other@example.com", null, true, HttpStatusCode.Forbidden)]
    [InlineData("admin@example.com", "GIAPAdmin", true, HttpStatusCode.Forbidden)]
    [InlineData(null, null, true, HttpStatusCode.Forbidden)]
    [InlineData("developer@example.com", null, false, HttpStatusCode.Unauthorized)]
    public async Task Dashboard_OnlyAllowsListedSignedInUser(
        string? email,
        string? role,
        bool signedIn,
        HttpStatusCode expectedStatus)
    {
        // Arrange
        fixture.SetCurrentUser(signedIn ? new DashboardTestUser(email, role) : null);

        // Act
        using HttpResponseMessage response = await fixture.Client.GetAsync("/_hangfire/");

        // Assert
        Assert.Equal(expectedStatus, response.StatusCode);
    }
}
