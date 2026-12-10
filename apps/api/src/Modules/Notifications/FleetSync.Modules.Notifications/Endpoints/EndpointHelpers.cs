using System.Security.Claims;
using FleetSync.Modules.Notifications.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FleetSync.Modules.Notifications.Endpoints;

// shortcut: copied from the Auth module's internal EndpointHelpers; move to a shared kernel when a third module needs them.
internal static class EndpointHelpers
{
    /// <summary>The signed-in user's id (the JWT "sub" claim; the host keeps claim names as issued).</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
                   ?? throw new InvalidOperationException("The access token has no subject claim."));

    /// <summary>RFC 9457 problem with a stable "errorCode"; validation errors also carry "errors" per field, like Auth's.</summary>
    public static ProblemHttpResult ToProblem(this NotificationError error)
    {
        var extensions = new Dictionary<string, object?> { ["errorCode"] = error.Code };
        if (error.FieldErrors is not null)
        {
            extensions["errors"] = error.FieldErrors;
        }

        return TypedResults.Problem(error.Detail, statusCode: error.StatusCode, title: error.Title, extensions: extensions);
    }
}
