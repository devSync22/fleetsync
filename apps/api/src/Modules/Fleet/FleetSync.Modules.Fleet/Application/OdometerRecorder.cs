using System.Data.Common;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Fleet.Application;

/// <summary>
/// Records odometer readings for other modules (<see cref="IOdometerRecorder"/>). Expected failures come back as
/// <see cref="FleetErrorCodes"/>, never as exceptions.
/// </summary>
internal sealed class OdometerRecorder(FleetDbContext db, TimeProvider clock) : IOdometerRecorder
{
    public Task<OdometerResult> RecordOdometerReadingAsync(
        RecordOdometerReading reading, CancellationToken cancellationToken = default) =>
        RecordAsync(db, reading, cancellationToken);

    public async Task<OdometerResult> RecordOdometerReadingAsync(
        RecordOdometerReading reading, DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await using var shared = await FleetDbContextOptions.CreateOnTransactionAsync(transaction, cancellationToken);
        return await RecordAsync(shared, reading, cancellationToken);
    }

    private async Task<OdometerResult> RecordAsync(
        FleetDbContext context, RecordOdometerReading reading, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(reading.ValueKm);

        // The readings aren't loaded: the new one is added as an insert, and CurrentOdometerKm holds the latest value.
        var vehicle = await context.Vehicles.SingleOrDefaultAsync(v => v.Id == reading.VehicleId, cancellationToken);
        if (vehicle is null)
        {
            return OdometerResult.Failed(FleetErrorCodes.VehicleNotFound, 0);
        }

        if (!vehicle.CanRecord(reading.ValueKm))
        {
            return OdometerResult.Failed(FleetErrorCodes.OdometerBelowLast, vehicle.CurrentOdometerKm);
        }

        var saved = vehicle.RecordReading(reading.ValueKm, reading.Source, reading.RecordedByUserId, clock.GetUtcNow());

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another reading for this vehicle won the race (xmin). Its value may be higher; the caller reads again.
            // No row was updated, so a shared transaction is still usable (the caller rolls it back).
            context.ChangeTracker.Clear();
            var current = await context.Vehicles.AsNoTracking()
                .Where(v => v.Id == reading.VehicleId)
                .Select(v => v.CurrentOdometerKm)
                .SingleAsync(cancellationToken);
            return OdometerResult.Failed(FleetErrorCodes.ConcurrentChange, current);
        }

        return OdometerResult.Recorded(saved.Id, vehicle.CurrentOdometerKm);
    }
}
