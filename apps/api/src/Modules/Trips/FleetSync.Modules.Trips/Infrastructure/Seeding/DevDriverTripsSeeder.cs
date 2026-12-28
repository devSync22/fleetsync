using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Infrastructure.Seeding;

/// <summary>
/// Development only (and only with <c>Trips:SeedDevelopmentData</c>): trips for the dev driver account so every driver
/// screen has something to show. First run: one trip today, two upcoming, two completed and one cancelled. Later runs:
/// adds a trip today when the driver has none, so Home never goes stale. Customers say "(sample)" and orders are
/// ORD-SAMPLE-*: these trips have no real order behind them. Runs after the Auth and Fleet seeders (registration order).
/// </summary>
internal sealed partial class DevDriverTripsSeeder(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    IOptions<TripsOptions> options,
    TimeProvider clock,
    ILogger<DevDriverTripsSeeder> logger) : IHostedService
{
    private const string DriverEmail = "driver@fleetsync.local";
    private const string MechanicEmail = "mechanic@fleetsync.local";
    private const string VehiclePlate = "WP LH-2045";

    /// <summary>
    /// shortcut: IStaffDirectory can't look up a coordinator by email, so seeded trips name no coordinator and the app
    /// leaves them out of "People on this trip"; use a real coordinator id when the directory offers one.
    /// </summary>
    private static readonly Guid SeedCoordinator = Guid.Parse("00000000-0000-7000-8000-00000000c0de");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !options.Value.SeedDevelopmentData)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var staff = services.GetRequiredService<IStaffDirectory>();
            var driver = (await staff.ListActiveDriversAsync(cancellationToken))
                .FirstOrDefault(d => string.Equals(d.Email, DriverEmail, StringComparison.OrdinalIgnoreCase));
            var mechanic = (await staff.ListActiveMechanicsAsync(cancellationToken))
                .FirstOrDefault(m => string.Equals(m.Email, MechanicEmail, StringComparison.OrdinalIgnoreCase));
            var vehicle = await services.GetRequiredService<IVehicleDirectory>()
                .FindVehicleByPlateAsync(VehiclePlate, cancellationToken);
            if (driver is null || mechanic is null || vehicle is null)
            {
                LogMissing();
                return;
            }

            var db = services.GetRequiredService<TripsDbContext>();
            var numbers = services.GetRequiredService<ITripNumbers>();
            var now = clock.GetUtcNow();
            var today = LocalTime.DayOf(now);
            var team = new Team(driver.UserId, mechanic.UserId, vehicle.Id, vehicle.CurrentOdometerKm);

            var mine = db.Trips.Where(t => t.DriverUserId == driver.UserId);
            var plans = !await mine.AnyAsync(cancellationToken)
                ? Plans(today)
                : await mine.AnyAsync(t => t.Status != TripStatus.Cancelled
                                           && t.PlannedStart >= LocalTime.At(today, TimeOnly.MinValue)
                                           && t.PlannedStart < LocalTime.At(today.AddDays(1), TimeOnly.MinValue),
                    cancellationToken)
                    ? []
                    : Plans(today).Where(p => p.DayOffset == 0 && p.Outcome == Outcome.Assigned).ToList();

            foreach (var plan in plans)
            {
                db.Trips.Add(Build(await numbers.NextAsync(cancellationToken), plan, today, team, now));
            }

            await db.SaveChangesAsync(cancellationToken);
            if (plans.Count > 0)
            {
                LogSeeded(plans.Count, DriverEmail);
            }
        }
        catch (Exception exception)
        {
            // Usually a migration isn't applied yet; the API should still start.
            LogSeedError(exception);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private enum Outcome
    {
        Assigned,
        Completed,
        Cancelled,
    }

    private sealed record Team(Guid Driver, Guid Mechanic, Guid Vehicle, int OdometerKm);

    private sealed record Plan(
        int DayOffset, TimeOnly Start, Outcome Outcome, string Customer, TripStop Pickup, TripStop Destination,
        TripCargo Cargo, int DistanceKm, string? Note = null);

    /// <summary>The trips of the driver mocks (Figma "Driver — Home", "Trip history"), relative to today.</summary>
    private static List<Plan> Plans(DateOnly today) =>
    [
        new(0, new TimeOnly(9, 30), Outcome.Assigned, "Colombo Pharma (sample)",
            new("No. 140, Sri Sangaraja Mawatha, Colombo 10", "Colombo 10", "Ruwini Fonseka", "+94771234567"),
            new("Main Street, Negombo", "Negombo", "Pradeep Kumara", "+94712345678"),
            new("cartons", "Medicines in 40 cool boxes", 2100, 40, "cool boxes", "Keep cool"), 38,
            "Unload at the side gate. Hospital store closes for lunch 12:00–13:00."),
        new(2, new TimeOnly(7, 0), Outcome.Assigned, "Hayleys Freight (sample)",
            new("Hayleys Freight yard, Wattala", "Wattala", "Chamara Silva", "+94770001122"),
            new("Kandy Distribution Centre", "Kandy", "Nuwan Jayasinghe", "+94770003344"),
            new("pallets", "Packaged foods on 8 pallets", 3200, 8, "pallets"), 112),
        new(4, new TimeOnly(8, 30), Outcome.Assigned, "Lanka Tiles (sample)",
            new("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "+94772145590"),
            new("Kurunegala Distribution Yard", "Kurunegala"),
            new("pallets", "Ceramic tiles", 3400, 12, "pallets", "Fragile"), 96),
        new(0, new TimeOnly(6, 0), Outcome.Completed, "Ceylon Biscuits (sample)",
            new("Pannipitiya factory", "Pannipitiya", "Sanjeewa Fernando", "+94770005566"),
            new("Galle wholesale store", "Galle", "Ishani de Silva", "+94770007788"),
            new("cartons", "Biscuits in 120 cartons", 1800, 120, "cartons"), 118),
        new(-3, new TimeOnly(10, 0), Outcome.Cancelled, "Dialog Axiata (sample)",
            new("Union Place warehouse", "Colombo 02"),
            new("Kadawatha store", "Kadawatha"),
            new("cartons", "Network equipment", 900, 30, "cartons"), 24),
        new(-9, new TimeOnly(7, 30), Outcome.Completed, "Keells Super (sample)",
            new("Keells DC, Kelaniya", "Kelaniya", "Roshan Perera", "+94770009900"),
            new("Keells Negombo", "Negombo"),
            new("bags", "Rice in 80 bags", 2000, 80, "bags"), 31),
    ];

    private Trip Build(string tripNumber, Plan plan, DateOnly today, Team team, DateTimeOffset now)
    {
        var start = LocalTime.At(today.AddDays(plan.DayOffset), plan.Start);
        var deliverBy = start.AddHours(3);
        var order = new TripOrder(
            Guid.CreateVersion7(now), $"{DriverTripSteps.SampleOrderPrefix}{tripNumber[4..]}", plan.Customer, plan.Pickup, plan.Destination,
            start, deliverBy, plan.Cargo, plan.DistanceKm, VehicleType.Light5t);

        // Each step is dated when it would have happened, so history and "this week" read naturally.
        var created = start.AddDays(-2) < now ? start.AddDays(-2) : now;
        var trip = Trip.Create(tripNumber, order, start, deliverBy, SeedCoordinator, plan.Note, created);
        trip.Assign(team.Vehicle, team.Driver, team.Mechanic, SeedCoordinator, null, created);

        switch (plan.Outcome)
        {
            case Outcome.Completed:
                var startKm = Math.Max(1, team.OdometerKm - (plan.DistanceKm * 3));
                trip.Start(team.Driver, startKm, start.AddMinutes(10));
                trip.RecordPickup(team.Driver, "Warehouse staff (sample)", PickupCargoCondition.AllLoaded, null,
                    start.AddMinutes(30));
                trip.RecordDelivery(team.Driver, start.AddHours(2));
                trip.Complete(team.Driver, startKm + plan.DistanceKm, start.AddHours(2).AddMinutes(10));
                break;
            case Outcome.Cancelled:
                trip.Cancel(SeedCoordinator, "Customer postponed the delivery (sample).", start.AddHours(-3));
                break;
        }

        return trip;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Count} development trips for {Email}.")]
    private partial void LogSeeded(int count, string email);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Development trips not seeded: the dev driver, mechanic or vehicle WP LH-2045 doesn't exist yet.")]
    private partial void LogMissing();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development trips not seeded. Is the trips migration applied?")]
    private partial void LogSeedError(Exception exception);
}
