using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Fleet.Application;

/// <summary>Reads vehicles for other modules (<see cref="IVehicleDirectory"/>) and for GET /api/fleet/vehicles.</summary>
internal sealed class VehicleDirectory(FleetDbContext db) : IVehicleDirectory
{
    public async Task<IReadOnlyList<VehicleInfo>> ListVehiclesAsync(CancellationToken cancellationToken = default) =>
        await db.Vehicles.AsNoTracking()
            .Where(v => v.Status != VehicleStatus.Retired)
            .OrderBy(v => v.Plate)
            .Select(ToInfo)
            .ToListAsync(cancellationToken);

    public Task<VehicleInfo?> FindVehicleAsync(Guid vehicleId, CancellationToken cancellationToken = default) =>
        db.Vehicles.AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(ToInfo)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<VehicleInfo>> FindVehiclesAsync(
        IReadOnlyCollection<Guid> vehicleIds, CancellationToken cancellationToken = default)
    {
        if (vehicleIds.Count == 0)
        {
            return [];
        }

        return await db.Vehicles.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .Select(ToInfo)
            .ToListAsync(cancellationToken);
    }

    public Task<VehicleInfo?> FindVehicleByPlateAsync(string plate, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plate))
        {
            return Task.FromResult<VehicleInfo?>(null);
        }

        var normalized = Vehicle.NormalizePlate(plate);
        return db.Vehicles.AsNoTracking()
            .Where(v => v.Plate == normalized)
            .Select(ToInfo)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Vehicle, VehicleInfo>> ToInfo = v => new VehicleInfo(
        v.Id, v.Plate, v.Make, v.Model, v.VehicleType, v.CapacityTonnes, v.HomeBase, v.Status, v.CurrentOdometerKm);
}
