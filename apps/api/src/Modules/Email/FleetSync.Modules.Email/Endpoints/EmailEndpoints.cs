using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Email.Endpoints;

internal static class EmailPolicies
{
    public const string FleetAdministrator = "RequireEmailFleetAdministrator";
}

/// <summary>REST routes under /api/emails (docs/email-management-system.md §8).</summary>
internal static class EmailEndpoints
{
    public static void MapEmailRoutes(this RouteGroupBuilder group)
    {
        // Email management routes will be mapped here when the Email endpoints are implemented.
    }
}
