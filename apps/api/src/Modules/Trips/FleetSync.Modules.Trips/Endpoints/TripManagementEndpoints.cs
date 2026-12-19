using System.Security.Claims;
using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

/// <summary>Monitor Active Trips, View Trip Details, Manage Trip and Cancel Trip (trips-availability-plan.md §7).</summary>
internal static class TripManagementEndpoints
{
    public static void MapTripManagementEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync)
            .WithName("ListTrips")
            .WithSummary("The Trips table: filter by status, search and day; counts per status; newest planned start first")
            .WithValidation<TripListQuery>();

        // Literal segments, mapped before /{tripNumber} so they win.
        group.MapGet("/attention", GetAttentionAsync)
            .WithName("GetTripsAttention")
            .WithSummary("Trips that need the coordinator (not started on time, end odometer missing) and the latest driver updates");

        group.MapGet("/{tripNumber}", GetAsync)
            .WithName("GetTrip")
            .WithSummary("Trip details: order, route, cargo, people, progress, assignment history and activity");

        group.MapGet("/{tripNumber}/candidates", GetCandidatesAsync)
            .WithName("GetTripChangeCandidates")
            .WithSummary("Every vehicle, active driver and active mechanic for changing this trip's assignment, checked " +
                         "against its window (or new times) with the trip itself left out of the overlap check")
            .WithValidation<TripWindowQuery>();

        group.MapPut("/{tripNumber}/assignment", AssignAsync)
            .WithName("AssignTrip")
            .WithSummary("Assign a draft (the order becomes trip-scheduled) or reassign before the driver starts (reason required)")
            .WithValidation<AssignTripRequest>();

        group.MapPost("/{tripNumber}/cancel", CancelAsync)
            .WithName("CancelTrip")
            .WithSummary("Cancel the trip and its order; refused once the cargo is picked up. A paid order awaits a full refund")
            .WithValidation<CancelTripRequest>();

        group.MapPost("/{tripNumber}/mark-completed", MarkCompletedAsync)
            .WithName("MarkTripCompleted")
            .WithSummary("Complete the trip for the driver (after the proof of delivery) with the ending odometer and a reason")
            .WithValidation<MarkTripCompletedRequest>();
    }

    private static async Task<Ok<TripListResponse>> ListAsync(
        [AsParameters] TripListQuery query, TripQueryService trips, CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.ListAsync(query, cancellationToken));

    private static async Task<Ok<TripAttentionResponse>> GetAttentionAsync(
        TripQueryService trips, CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetAttentionAsync(cancellationToken));

    private static async Task<Results<Ok<TripDetailResponse>, ProblemHttpResult>> GetAsync(
        string tripNumber, TripQueryService trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetDetailAsync(tripNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TripCandidatesResponse>, ProblemHttpResult>> GetCandidatesAsync(
        string tripNumber, [AsParameters] TripWindowQuery query, TripCreationService trips,
        CancellationToken cancellationToken)
    {
        var result = await trips.GetCandidatesForTripAsync(tripNumber, query, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TripDetailResponse>, ProblemHttpResult>> AssignAsync(
        string tripNumber, AssignTripRequest request, ClaimsPrincipal user, TripChangeService trips,
        CancellationToken cancellationToken)
    {
        var result = await trips.AssignAsync(tripNumber, request, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TripCancellationResponse>, ProblemHttpResult>> CancelAsync(
        string tripNumber, CancelTripRequest request, ClaimsPrincipal user, TripChangeService trips,
        CancellationToken cancellationToken)
    {
        var result = await trips.CancelAsync(tripNumber, request, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<TripDetailResponse>, ProblemHttpResult>> MarkCompletedAsync(
        string tripNumber, MarkTripCompletedRequest request, ClaimsPrincipal user, TripCompletionService trips,
        CancellationToken cancellationToken)
    {
        var result = await trips.MarkCompletedAsync(tripNumber, request, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
