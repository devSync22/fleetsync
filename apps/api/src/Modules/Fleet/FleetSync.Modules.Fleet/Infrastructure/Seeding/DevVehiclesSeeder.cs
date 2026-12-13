using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Fleet.Infrastructure.Seeding;

/// <summary>
/// Development only (and only with <c>Fleet:SeedDevelopmentData</c>): when the <c>fleet</c> schema has no vehicles,
/// adds the ones the web mocks show. The development database is shared (ADR-0003), so it never touches existing data.
/// </summary>
internal sealed partial class DevVehiclesSeeder(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    IOptions<FleetOptions> options,
    TimeProvider clock,
    ILogger<DevVehiclesSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !options.Value.SeedDevelopmentData)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();

            if (await db.Vehicles.AnyAsync(cancellationToken))
            {
                return;
            }

            db.Vehicles.AddRange(Build(clock.GetUtcNow()));
            await db.SaveChangesAsync(cancellationToken);
            LogSeeded(DevVehicleSeeds.Vehicles.Count);
        }
        catch (Exception exception)
        {
            // Usually the fleet migration isn't applied yet, or a teammate seeded at the same moment.
            LogSeedError(exception);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The seed vehicles, built through the domain (internal so a unit test can check them).</summary>
    internal static IEnumerable<Vehicle> Build(DateTimeOffset now) =>
        DevVehicleSeeds.Vehicles.Select(s => Vehicle.Register(
            s.Plate, s.Make, s.Model, s.Type, s.CapacityTonnes, s.HomeBase, s.OdometerKm, registeredByUserId: null, now));

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Count} development vehicles.")]
    private partial void LogSeeded(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development vehicles not seeded. Is the fleet migration applied?")]
    private partial void LogSeedError(Exception exception);
}
