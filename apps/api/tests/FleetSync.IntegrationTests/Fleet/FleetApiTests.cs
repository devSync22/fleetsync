using System.Net;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Fleet;

/// <summary>
/// The Fleet module against PostgreSQL: the vehicle list, the contract other modules use, and odometer readings that
/// never go down. Every test registers its own vehicles under unique plates.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class FleetApiTests(AuthApiFactory factory)
{
    private static string UniquePlate() => $"T{Random.Shared.Next(100, 999)} LT-{Random.Shared.Next(1000, 9999)}";

    private async Task<Vehicle> AddVehicleAsync(
        string? plate = null, int odometerKm = 50_000, VehicleStatus status = VehicleStatus.Available)
    {
        var vehicle = Vehicle.Register(
            plate ?? UniquePlate(), "Isuzu", "Forward", VehicleType.Heavy14t, 12, "Colombo depot", odometerKm, null,
            DateTimeOffset.UtcNow);
        vehicle.ChangeStatus(status);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    private async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    [Fact]
    public async Task List_ShowsVehicles_ButNotRetiredOnes()
    {
        var active = await AddVehicleAsync();
        var retired = await AddVehicleAsync(status: VehicleStatus.Retired);

        using var client = ClientFor(factory, FleetSyncRoles.Coordinator);
        using var response = await client.GetAsync("/api/fleet/vehicles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var item = body.EnumerateArray().Single(v => v.GetProperty("plate").GetString() == active.Plate);
        Assert.Equal("heavy-14", item.GetProperty("vehicleType").GetString());
        Assert.Equal("available", item.GetProperty("status").GetString());
        Assert.Equal(50_000, item.GetProperty("currentOdometerKm").GetInt32());
        Assert.Equal("Isuzu Forward", item.GetProperty("description").GetString());
        Assert.DoesNotContain(body.EnumerateArray(), v => v.GetProperty("plate").GetString() == retired.Plate);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    [InlineData(FleetSyncRoles.Driver)]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    public async Task List_IsForCoordinatorsOnly(string role)
    {
        using var client = ClientFor(factory, role);

        using var response = await client.GetAsync("/api/fleet/vehicles");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task List_NeedsASignedInUser()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/fleet/vehicles");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Directory_FindsByIdAndByPlate_AndKeepsRetiredVehiclesFindable()
    {
        var vehicle = await AddVehicleAsync(status: VehicleStatus.Retired);

        var (byId, byPlate, many) = await WithScopeAsync(async services =>
        {
            var directory = services.GetRequiredService<IVehicleDirectory>();
            return (
                await directory.FindVehicleAsync(vehicle.Id),
                await directory.FindVehicleByPlateAsync($"  {vehicle.Plate.ToLowerInvariant()} "),
                await directory.FindVehiclesAsync([vehicle.Id, Guid.NewGuid()]));
        });

        Assert.Equal(vehicle.Plate, byId?.Plate);
        Assert.Equal(VehicleStatus.Retired, byId?.Status);
        Assert.Equal(vehicle.Id, byPlate?.Id);
        Assert.Equal(vehicle.Id, Assert.Single(many).Id);
    }

    [Fact]
    public async Task Plate_IsUnique()
    {
        var vehicle = await AddVehicleAsync();

        await Assert.ThrowsAsync<DbUpdateException>(() => AddVehicleAsync(vehicle.Plate.ToLowerInvariant()));
    }

    [Fact]
    public async Task RecordReading_SavesItAndMovesTheOdometer()
    {
        var vehicle = await AddVehicleAsync(odometerKm: 50_000);
        var driver = Guid.CreateVersion7();

        var result = await RecordAsync(new RecordOdometerReading(vehicle.Id, 50_320, OdometerSource.TripEnd, driver));

        Assert.True(result.Succeeded);
        Assert.Equal(50_320, result.CurrentOdometerKm);

        var readings = await WithScopeAsync(services => services.GetRequiredService<FleetDbContext>()
            .OdometerReadings.AsNoTracking()
            .Where(r => r.VehicleId == vehicle.Id)
            .OrderBy(r => r.ValueKm)
            .ToListAsync());
        Assert.Equal([50_000, 50_320], readings.Select(r => r.ValueKm));
        Assert.Equal(driver, readings[1].RecordedByUserId);
        Assert.Equal(result.ReadingId, readings[1].Id);
    }

    [Fact]
    public async Task RecordReading_RefusesALowerValue()
    {
        var vehicle = await AddVehicleAsync(odometerKm: 50_000);

        var result = await RecordAsync(
            new RecordOdometerReading(vehicle.Id, 49_000, OdometerSource.TripStart, Guid.CreateVersion7()));

        Assert.False(result.Succeeded);
        Assert.Equal(FleetErrorCodes.OdometerBelowLast, result.ErrorCode);
        Assert.Equal(50_000, result.CurrentOdometerKm);
    }

    [Fact]
    public async Task RecordReading_UnknownVehicle()
    {
        var result = await RecordAsync(
            new RecordOdometerReading(Guid.NewGuid(), 10, OdometerSource.Manual, Guid.CreateVersion7()));

        Assert.Equal(FleetErrorCodes.VehicleNotFound, result.ErrorCode);
    }

    [Fact]
    public async Task RecordReading_TwoAtOnce_OnlyOneWins()
    {
        // Each reading runs in its own scope (its own DbContext), like two drivers' requests.
        var vehicle = await AddVehicleAsync(odometerKm: 50_000);
        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var firstDb = first.ServiceProvider.GetRequiredService<FleetDbContext>();
        var secondDb = second.ServiceProvider.GetRequiredService<FleetDbContext>();

        // Both load the vehicle at 50,000 km before either saves.
        var a = await firstDb.Vehicles.SingleAsync(v => v.Id == vehicle.Id);
        var b = await secondDb.Vehicles.SingleAsync(v => v.Id == vehicle.Id);
        a.RecordReading(50_100, OdometerSource.Manual, Guid.CreateVersion7(), DateTimeOffset.UtcNow);
        b.RecordReading(50_200, OdometerSource.Manual, Guid.CreateVersion7(), DateTimeOffset.UtcNow);

        await firstDb.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondDb.SaveChangesAsync());
    }

    private Task<OdometerResult> RecordAsync(RecordOdometerReading reading) =>
        WithScopeAsync(services => services.GetRequiredService<IOdometerRecorder>().RecordOdometerReadingAsync(reading));
}
