using FleetSync.Modules.Fleet.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Fleet.Endpoints;

/// <summary>
/// Read-only vehicle list for the coordinator. The Fleet Administrator's Manage Vehicles endpoints (add, edit, status,
/// retire) are in <see cref="AdminVehicleEndpoints"/> under /api/fleet/admin (KAN-233).
/// </summary>
internal static class VehicleEndpoints
{
    public static void MapVehicleEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/vehicles", ListAsync)
            .WithName("ListVehicles")
            .WithSummary("Every vehicle that isn't retired, ordered by plate, with its current odometer");
    }

    private static async Task<Ok<IReadOnlyList<VehicleInfo>>> ListAsync(
        IVehicleDirectory vehicles,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await vehicles.ListVehiclesAsync(cancellationToken));
}
