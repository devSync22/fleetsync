using System.Security.Claims;
using FleetSync.Modules.Trips.Application.DriverTrips;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

/// <summary>Driver — Home, Trips and Profile reads under /api/trips/driver (trips-driver-module-plan.md §4).</summary>
internal static class DriverTripEndpoints
{
    public static void MapDriverTripEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/today", GetTodayAsync)
            .WithName("GetDriverTodayTrip")
            .WithSummary("The trip in progress, otherwise the one scheduled today (assigned first, then completed); " +
                         "204 when there is none");

        group.MapGet("/upcoming", GetUpcomingAsync)
            .WithName("GetDriverUpcomingTrips")
            .WithSummary("Assigned trips on later days, soonest first (page, pageSize: default 20, max 100)")
            .WithValidation<DriverTripPageQuery>();

        group.MapGet("/history", GetHistoryAsync)
            .WithName("GetDriverTripHistory")
            .WithSummary("Completed and cancelled trips, newest first (page, pageSize: default 20, max 100)")
            .WithValidation<DriverTripPageQuery>();

        group.MapGet("/stats/week", GetWeeklyStatsAsync)
            .WithName("GetDriverWeeklyStats")
            .WithSummary("Trips completed since Monday 00:00 Sri Lanka time and the distance driven");

        group.MapGet("/profile", GetProfileAsync)
            .WithName("GetDriverProfile")
            .WithSummary("The signed-in driver's profile; fields not yet available are null");

        group.MapGet("/{tripNumber}", GetTripAsync)
            .WithName("GetDriverTrip")
            .WithSummary("One of the driver's trips by number; 404 for any trip not assigned to them");
    }

    private static async Task<Results<Ok<DriverTripResponse>, NoContent>> GetTodayAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken) =>
        await trips.GetTodayAsync(user.GetUserId(), cancellationToken) is { } trip
            ? TypedResults.Ok(trip)
            : TypedResults.NoContent();

    private static async Task<Ok<PagedResponse<DriverTripResponse>>> GetUpcomingAsync(
        [AsParameters] DriverTripPageQuery page, ClaimsPrincipal user, DriverTripQueries trips,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetUpcomingAsync(user.GetUserId(), page, cancellationToken));

    private static async Task<Ok<PagedResponse<DriverTripResponse>>> GetHistoryAsync(
        [AsParameters] DriverTripPageQuery page, ClaimsPrincipal user, DriverTripQueries trips,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetHistoryAsync(user.GetUserId(), page, cancellationToken));

    private static async Task<Ok<WeeklyStatsResponse>> GetWeeklyStatsAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetWeeklyStatsAsync(user.GetUserId(), cancellationToken));

    private static async Task<Results<Ok<DriverProfileResponse>, ProblemHttpResult>> GetProfileAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetProfileAsync(user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DriverTripResponse>, ProblemHttpResult>> GetTripAsync(
        string tripNumber, ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetTripAsync(user.GetUserId(), tripNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
