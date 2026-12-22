using System.Security.Claims;
using DfE.GIAP.Web.Extensions;
using Hangfire.Dashboard;

namespace DfE.GIAP.Web.Features.Hangfire;

internal sealed class HangfireDashboardAuthorizationFilter(IConfiguration configuration) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context) => IsAllowed(context.GetHttpContext().User);

    internal bool IsAllowed(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        string email = user.GetUserEmail();
        string allowedEmails = configuration["HangfireDashboard:AllowedEmails"];
        return !string.IsNullOrWhiteSpace(email) &&
            !string.IsNullOrWhiteSpace(allowedEmails) &&
            allowedEmails.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(allowedEmail => string.Equals(allowedEmail, email, StringComparison.OrdinalIgnoreCase));
    }
}
