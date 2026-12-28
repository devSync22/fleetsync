using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// Slice 4 against PostgreSQL: GET /api/availability/day shows each vehicle, driver and mechanic with their trips on one
/// Sri Lankan day, clipped at midnight, with the mechanic's peak load, workshop blocks and coordinator-only access.
/// Other tests share the database, so every assertion looks only at the vehicles and people this test created.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AvailabilityApiTests(AuthApiFactory factory)
{
    private static readonly TimeZoneInfo Colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    /// <summary>A day far enough ahead that no "late" or "in progress" logic applies.</summary>
    private static readonly DateOnly Day = Today().AddDays(10);

    private HttpClient Coordinator() => ClientFor(factory, FleetSyncRoles.Coordinator);

    [Fact]
    public async Task Day_ShowsTheTripOnItsVehicleDriverAndMechanic()
    {
        var team = await TeamAsync();
        var tripNumber = await CreateAssignedAsync(team, At(Day, 9), At(Day, 13, 30));
        using var client = Coordinator();

        var body = await GetDayAsync(client, Day);

        Assert.Equal(Day.ToString("yyyy-MM-dd"), body.GetProperty("date").GetString());
        Assert.Equal(60, body.GetProperty("turnaroundMinutes").GetInt32());
        Assert.Equal(3, body.GetProperty("maxTripsPerMechanic").GetInt32());

        var vehicle = Find(body, "vehicles", "vehicleId", team.Vehicle.Id);
        Assert.Equal(team.Vehicle.Plate, vehicle.GetProperty("plate").GetString());
        Assert.Equal("Isuzu Forward", vehicle.GetProperty("model").GetString());
        Assert.Equal("available", vehicle.GetProperty("status").GetString());
        var booking = Assert.Single(vehicle.GetProperty("bookings").EnumerateArray());
        Assert.Equal("trip", booking.GetProperty("kind").GetString());
        Assert.Equal(tripNumber, booking.GetProperty("label").GetString());
        Assert.Equal("assigned", booking.GetProperty("tripStatus").GetString());
        Assert.Equal("09:00", booking.GetProperty("startTime").GetString());
        Assert.Equal("13:30", booking.GetProperty("endTime").GetString());

        var driver = Find(body, "drivers", "userId", team.Driver);
        Assert.Equal(team.DriverName, driver.GetProperty("fullName").GetString());
        Assert.Equal("DT", driver.GetProperty("initials").GetString());
        Assert.Equal("heavy", driver.GetProperty("licenceClass").GetString());
        Assert.True(driver.GetProperty("licenceValid").GetBoolean());
        Assert.Equal(tripNumber, Assert.Single(driver.GetProperty("bookings").EnumerateArray()).GetProperty("label").GetString());

        var mechanic = Find(body, "mechanics", "userId", team.Mechanic);
        Assert.Equal(1, mechanic.GetProperty("peakOverlappingTrips").GetInt32());
        Assert.Single(mechanic.GetProperty("bookings").EnumerateArray());

        // The day before and the day after: everyone is listed, with nothing booked.
        var before = await GetDayAsync(client, Day.AddDays(-1));
        Assert.Empty(Find(before, "vehicles", "vehicleId", team.Vehicle.Id).GetProperty("bookings").EnumerateArray());
        Assert.Empty(Find(before, "drivers", "userId", team.Driver).GetProperty("bookings").EnumerateArray());
    }

    [Fact]
    public async Task ATripPastMidnight_IsClippedOnBothDays()
    {
        var team = await TeamAsync();
        await CreateAssignedAsync(team, At(Day, 22), At(Day.AddDays(1), 3));
        using var client = Coordinator();

        var first = Find(await GetDayAsync(client, Day), "drivers", "userId", team.Driver);
        var second = Find(await GetDayAsync(client, Day.AddDays(1)), "drivers", "userId", team.Driver);

        var evening = Assert.Single(first.GetProperty("bookings").EnumerateArray());
        Assert.Equal(("22:00", "24:00"), (evening.GetProperty("startTime").GetString(), evening.GetProperty("endTime").GetString()));
        var night = Assert.Single(second.GetProperty("bookings").EnumerateArray());
        Assert.Equal(("00:00", "03:00"), (night.GetProperty("startTime").GetString(), night.GetProperty("endTime").GetString()));
    }

    [Fact]
    public async Task AMechanicOnOverlappingTrips_ShowsThePeakLoad()
    {
        var first = await TeamAsync();
        var second = await TeamAsync() with { Mechanic = first.Mechanic };
        var third = await TeamAsync() with { Mechanic = first.Mechanic };
        await CreateAssignedAsync(first, At(Day, 8), At(Day, 12));
        await CreateAssignedAsync(second, At(Day, 10), At(Day, 14));
        await CreateAssignedAsync(third, At(Day, 16), At(Day, 18));
        using var client = Coordinator();

        var mechanic = Find(await GetDayAsync(client, Day), "mechanics", "userId", first.Mechanic);

        Assert.Equal(3, mechanic.GetProperty("bookings").GetArrayLength());
        Assert.Equal(2, mechanic.GetProperty("peakOverlappingTrips").GetInt32());
    }

    [Fact]
    public async Task ACancelledTrip_FreesItsVehicleAndPeople()
    {
        var team = await TeamAsync();
        var tripNumber = await CreateAssignedAsync(team, At(Day, 9), At(Day, 12));
        using var client = Coordinator();
        using var cancel = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/cancel", new { reason = "Customer postponed" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var body = await GetDayAsync(client, Day);

        Assert.Empty(Find(body, "vehicles", "vehicleId", team.Vehicle.Id).GetProperty("bookings").EnumerateArray());
        Assert.Empty(Find(body, "drivers", "userId", team.Driver).GetProperty("bookings").EnumerateArray());
        Assert.Empty(Find(body, "mechanics", "userId", team.Mechanic).GetProperty("bookings").EnumerateArray());
    }

    [Fact]
    public async Task AVehicleUnderMaintenance_IsInTheWorkshopFromTodayOn()
    {
        var vehicle = await AddVehicleAsync(VehicleStatus.UnderMaintenance);
        using var client = Coordinator();

        var today = Find(await GetDayAsync(client, Today()), "vehicles", "vehicleId", vehicle.Id);
        var yesterday = Find(await GetDayAsync(client, Today().AddDays(-1)), "vehicles", "vehicleId", vehicle.Id);

        Assert.Equal("under-maintenance", today.GetProperty("status").GetString());
        var block = Assert.Single(today.GetProperty("bookings").EnumerateArray());
        Assert.Equal("service", block.GetProperty("kind").GetString());
        Assert.Equal("Service", block.GetProperty("label").GetString());
        Assert.Equal(("00:00", "24:00"), (block.GetProperty("startTime").GetString(), block.GetProperty("endTime").GetString()));
        Assert.Empty(yesterday.GetProperty("bookings").EnumerateArray());
    }

    [Fact]
    public async Task InactiveDrivers_AreNotListed()
    {
        var inactive = await CreateDriverAsync(factory, active: false);
        using var client = Coordinator();

        var body = await GetDayAsync(client, Day);

        Assert.DoesNotContain(body.GetProperty("drivers").EnumerateArray(),
            d => d.GetProperty("userId").GetGuid() == inactive);
    }

    [Theory]
    [InlineData("/api/availability/day")]
    [InlineData("/api/availability/day?date=tomorrow")]
    [InlineData("/api/availability/day?date=2099-01-01")]
    public async Task Day_NeedsAValidDateWithinAYear(string url)
    {
        using var client = Coordinator();

        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    [InlineData(FleetSyncRoles.Driver)]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    public async Task Day_IsForCoordinatorsOnly(string role)
    {
        using var client = ClientFor(factory, role);

        using var response = await client.GetAsync($"/api/availability/day?date={Day:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private sealed record Team(Vehicle Vehicle, Guid Driver, string DriverName, Guid Mechanic);

    private async Task<Team> TeamAsync()
    {
        var driverName = $"Driver T{Guid.NewGuid().ToString("N")[..6]}";
        return new Team(
            await AddVehicleAsync(),
            await CreateDriverAsync(factory, name: driverName, licenceExpiry: Today().AddYears(2)),
            driverName,
            await CreateMechanicAsync(factory));
    }

    private async Task<string> CreateAssignedAsync(Team team, DateTimeOffset start, DateTimeOffset end)
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();
        using var response = await client.PostAsJsonAsync("/api/trips", new
        {
            orderNumber = order.OrderNumber,
            plannedStart = start,
            plannedEnd = end,
            vehicleId = team.Vehicle.Id,
            driverUserId = team.Driver,
            mechanicUserId = team.Mechanic,
        });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Create trip failed: {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("tripNumber").GetString()!;
    }

    private async Task<Vehicle> AddVehicleAsync(VehicleStatus status = VehicleStatus.Available)
    {
        var vehicle = Vehicle.Register(
            $"T{Random.Shared.Next(100, 999)} AV-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Forward", VehicleType.Heavy9t,
            9, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        if (status != VehicleStatus.Available)
        {
            vehicle.ChangeStatus(status);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    private static async Task<JsonElement> GetDayAsync(HttpClient client, DateOnly date)
    {
        using var response = await client.GetAsync($"/api/availability/day?date={date:yyyy-MM-dd}");
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected OK, got {response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static JsonElement Find(JsonElement body, string list, string idProperty, Guid id) =>
        Assert.Single(body.GetProperty(list).EnumerateArray(), e => e.GetProperty(idProperty).GetGuid() == id);

    private static DateOnly Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Colombo).DateTime);

    /// <summary>A Sri Lankan wall-clock time on <paramref name="day"/>, as UTC.</summary>
    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0)
    {
        var local = day.ToDateTime(new TimeOnly(hour, minute));
        return new DateTimeOffset(local, Colombo.GetUtcOffset(local)).ToUniversalTime();
    }
}
