using System.Security.Claims;
using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

/// <summary>Create trip: choose an order, see who and what fits, create the trip (trips-availability-plan.md §7).</summary>
internal static class TripCreationEndpoints
{
    public static void MapTripCreationEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/ready-orders", GetReadyOrdersAsync)
            .WithName("GetTripReadyOrders")
            .WithSummary("Accepted, paid orders that don't have a trip yet, earliest pickup first");

        group.MapGet("/candidates", GetCandidatesAsync)
            .WithName("GetTripCandidates")
            .WithSummary("Every vehicle, active driver and active mechanic for an order's trip window, available ones first, " +
                         "each with the reasons it can't be used")
            .WithValidation<TripCandidatesQuery>();

        group.MapPost("/", CreateAsync)
            .WithName("CreateTrip")
            .WithSummary("Create a trip for a ready order: with a vehicle, driver and mechanic it is assigned and the order " +
                         "becomes trip-scheduled; with none it is saved as a draft")
            .WithValidation<CreateTripRequest>();
    }

    private static async Task<Ok<IReadOnlyList<ReadyOrderResponse>>> GetReadyOrdersAsync(
        TripCreationService trips, CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetReadyOrdersAsync(cancellationToken));

    private static async Task<Results<Ok<TripCandidatesResponse>, ProblemHttpResult>> GetCandidatesAsync(
        [AsParameters] TripCandidatesQuery query, TripCreationService trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetCandidatesAsync(query, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Created<CreatedTripResponse>, ProblemHttpResult>> CreateAsync(
        CreateTripRequest request, ClaimsPrincipal user, TripCreationService trips, CancellationToken cancellationToken)
    {
        var result = await trips.CreateAsync(request, user.GetUserId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{TripsModule.RoutePrefix}/{result.Value.TripNumber}", result.Value)
            : result.Error.ToProblem();
    }
}
