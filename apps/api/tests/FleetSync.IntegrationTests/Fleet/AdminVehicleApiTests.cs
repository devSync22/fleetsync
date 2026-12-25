using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Fleet;

/// <summary>
/// The Fleet Administrator's Manage Vehicles endpoints (KAN-233) against PostgreSQL: add, list with counts, edit,
/// status changes and who may use them. Every test adds its own vehicles under unique plates.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AdminVehicleApiTests(AuthApiFactory factory)
{
    private static string UniquePlate() => $"A{Random.Shared.Next(100, 999)} AD-{Random.Shared.Next(1000, 9999)}";

    private static object NewVehicle(string plate, string? chassis = null, int odometerKm = 84_200) => new
    {
        plate,
        make = "Isuzu",
        model = "NPR",
        modelYear = 2021,
        chassisNumber = chassis,
        vehicleType = "light-5",
        capacityTonnes = 5,
        homeBase = "Colombo depot",
        odometerKm,
    };

    private static string Url(string plate) => $"/api/fleet/admin/vehicles/{Uri.EscapeDataString(plate)}";

    [Fact]
    public async Task Admin_adds_a_vehicle_and_finds_it_in_the_list()
    {
        var plate = UniquePlate();
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);

        var created = await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate.ToLowerInvariant()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await ReadJsonAsync(created);
        Assert.Equal(plate, body.GetProperty("plate").GetString());
        Assert.Equal("available", body.GetProperty("status").GetString());
        Assert.Equal(2021, body.GetProperty("modelYear").GetInt32());

        var list = await ReadJsonAsync(await admin.GetAsync($"/api/fleet/admin/vehicles?search={Uri.EscapeDataString(plate)}"));
        Assert.Equal(plate, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("plate").GetString());
        Assert.True(list.GetProperty("statusCounts").GetProperty("available").GetInt32() >= 1);

        // The coordinator's list (and the Trips module through the contract) see it too.
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);
        var coordinatorList = JsonDocument.Parse(await coordinator.GetStringAsync("/api/fleet/vehicles")).RootElement;
        Assert.Contains(coordinatorList.EnumerateArray(), v => v.GetProperty("plate").GetString() == plate);
    }

    [Fact]
    public async Task Plates_and_chassis_numbers_are_unique()
    {
        var plate = UniquePlate();
        var chassis = $"JAL{Guid.NewGuid():N}"[..17].ToUpperInvariant();
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);
        (await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate, chassis))).EnsureSuccessStatusCode();

        await AssertProblemAsync(
            await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate)), HttpStatusCode.Conflict, FleetErrorCodes.PlateTaken);
        await AssertProblemAsync(
            await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(UniquePlate(), chassis.ToLowerInvariant())),
            HttpStatusCode.Conflict, FleetErrorCodes.ChassisTaken);
    }

    [Fact]
    public async Task Bad_form_values_come_back_as_field_errors()
    {
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);

        var response = await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", new
        {
            plate = "", model = "", vehicleType = "light-5", capacityTonnes = 0, homeBase = "", odometerKm = -5,
        });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        var fields = problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "plate", "model", "capacityTonnes", "homeBase", "odometerKm" }, fields);
    }

    [Fact]
    public async Task Editing_keeps_the_plate_and_saves_a_higher_odometer_as_a_reading()
    {
        var plate = UniquePlate();
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);
        (await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate))).EnsureSuccessStatusCode();

        var edited = await ReadJsonAsync(await admin.PutAsJsonAsync(Url(plate), new
        {
            make = "Mitsubishi", model = "Fuso Canter", modelYear = 2022, vehicleType = "heavy-9", capacityTonnes = 9,
            homeBase = "Kurunegala yard", odometerKm = 85_000,
        }));
        Assert.Equal(plate, edited.GetProperty("plate").GetString());
        Assert.Equal("heavy-9", edited.GetProperty("vehicleType").GetString());
        Assert.Equal(85_000, edited.GetProperty("currentOdometerKm").GetInt32());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        var readings = await db.Vehicles.Where(v => v.Plate == plate).SelectMany(v => v.Readings).CountAsync();
        Assert.Equal(2, readings);

        // Going backwards is refused.
        await AssertProblemAsync(
            await admin.PutAsJsonAsync(Url(plate), new
            {
                model = "Fuso Canter", vehicleType = "heavy-9", capacityTonnes = 9, homeBase = "Kurunegala yard", odometerKm = 80_000,
            }),
            HttpStatusCode.Conflict, FleetErrorCodes.OdometerBelowLast);
    }

    [Fact]
    public async Task Retiring_is_final_and_hides_the_vehicle_from_the_default_list()
    {
        var plate = UniquePlate();
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);
        (await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate))).EnsureSuccessStatusCode();

        var maintenance = await ReadJsonAsync(await admin.PutAsJsonAsync($"{Url(plate)}/status", new { status = "under-maintenance" }));
        Assert.Equal("under-maintenance", maintenance.GetProperty("status").GetString());

        (await admin.PutAsJsonAsync($"{Url(plate)}/status", new { status = "retired" })).EnsureSuccessStatusCode();
        await AssertProblemAsync(
            await admin.PutAsJsonAsync($"{Url(plate)}/status", new { status = "available" }), HttpStatusCode.Conflict, FleetErrorCodes.VehicleRetired);

        var active = await ReadJsonAsync(await admin.GetAsync($"/api/fleet/admin/vehicles?search={Uri.EscapeDataString(plate)}"));
        Assert.Equal(0, active.GetProperty("totalCount").GetInt32());
        var retired = await ReadJsonAsync(await admin.GetAsync($"/api/fleet/admin/vehicles?search={Uri.EscapeDataString(plate)}&status=retired"));
        Assert.Equal(1, retired.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task List_filters_use_the_json_names_and_reject_unknown_values()
    {
        var plate = UniquePlate();
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);
        (await admin.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(plate))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"{Url(plate)}/status", new { status = "under-maintenance" })).EnsureSuccessStatusCode();

        var search = Uri.EscapeDataString(plate);
        var found = await ReadJsonAsync(await admin.GetAsync($"/api/fleet/admin/vehicles?search={search}&type=light-5&status=under-maintenance"));
        Assert.Equal(1, found.GetProperty("totalCount").GetInt32());
        var otherType = await ReadJsonAsync(await admin.GetAsync($"/api/fleet/admin/vehicles?search={search}&type=heavy-14"));
        Assert.Equal(0, otherType.GetProperty("totalCount").GetInt32());

        var problem = await AssertProblemAsync(
            await admin.GetAsync("/api/fleet/admin/vehicles?status=parked&type=bus"), HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("status", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("type", out _));
    }

    [Fact]
    public async Task Only_the_fleet_administrator_manages_vehicles()
    {
        using var coordinator = ClientFor(factory, FleetSyncRoles.Coordinator);
        using var owner = ClientFor(factory, FleetSyncRoles.Owner);
        using var admin = ClientFor(factory, FleetSyncRoles.FleetAdministrator);

        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.GetAsync("/api/fleet/admin/vehicles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/fleet/admin/vehicles", NewVehicle(UniquePlate()))).StatusCode);
        // The coordinator's read-only list stays coordinator-only.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/fleet/vehicles")).StatusCode);

        await AssertProblemAsync(await admin.GetAsync(Url("ZZ NO-0000")), HttpStatusCode.NotFound, FleetErrorCodes.VehicleNotFound);
    }
}
