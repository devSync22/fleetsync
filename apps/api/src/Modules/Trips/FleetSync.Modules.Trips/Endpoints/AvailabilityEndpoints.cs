using FleetSync.Modules.Trips.Application.Availability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

/// <summary>The Availability page (trips-availability-plan.md §7).</summary>
internal static class AvailabilityEndpoints
{
    public static void MapAvailabilityEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/day", GetDayAsync)
            .WithName("GetAvailabilityDay")
            .WithSummary("Every vehicle, active driver and active mechanic with their trips (and workshop time) on one " +
                         "Sri Lankan day, as UTC instants and as clipped HH:mm times for the timeline")
            .WithValidation<AvailabilityDayQuery>();
    }

    private static async Task<Ok<AvailabilityDayResponse>> GetDayAsync(
        [AsParameters] AvailabilityDayQuery query, AvailabilityDayService availability, CancellationToken cancellationToken) =>
        TypedResults.Ok(await availability.GetDayAsync(query.Date!.Value, cancellationToken));
}
