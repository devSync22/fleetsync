using System.Security.Claims;

namespace FleetSync.Modules.Notifications.Endpoints;

// shortcut: copied from the Auth module's internal EndpointHelpers; move to a shared kernel when a third module needs them.
internal static class EndpointHelpers
{
    /// <summary>The signed-in user's id (the JWT "sub" claim; the host keeps claim names as issued).</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
                   ?? throw new InvalidOperationException("The access token has no subject claim."));
}
