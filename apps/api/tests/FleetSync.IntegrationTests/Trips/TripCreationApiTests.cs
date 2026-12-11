using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// Slice 2 against PostgreSQL: ready orders, candidates, creating a trip (assigned or draft), the availability rules,
/// no double booking (including two coordinators at once) and coordinator-only access.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TripCreationApiTests(AuthApiFactory factory)
{
    private HttpClient Coordinator() => ClientFor(factory, FleetSyncRoles.Coordinator);

    // ── Ready orders ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ReadyOrders_ListPaidOrdersWithTheirWindow_ButNotUnpaidOrOnesWithADraft()
    {
        var paid = await TripsTestHelpers.CreateOrderAsync(factory);
        var unpaid = await TripsTestHelpers.CreateOrderAsync(factory, paid: false);
        var drafted = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();
        (await CreateAsync(client, new { orderNumber = drafted.OrderNumber })).EnsureSuccessStatusCode();

        var orders = (await GetJsonAsync(client, "/api/trips/ready-orders")).EnumerateArray().ToList();

        var item = orders.Single(o => o.GetProperty("orderNumber").GetString() == paid.OrderNumber);
        Assert.Equal("heavy-9", item.GetProperty("vehicleType").GetString());
        Assert.Equal("Nugegoda", item.GetProperty("pickup").GetProperty("city").GetString());
        Assert.Equal(6200m, item.GetProperty("cargo").GetProperty("weightKg").GetDecimal());
        Assert.Equal(item.GetProperty("deliverBy").GetDateTimeOffset(), item.GetProperty("plannedEnd").GetDateTimeOffset());
        Assert.DoesNotContain(orders, o => o.GetProperty("orderNumber").GetString() == unpaid.OrderNumber);
        Assert.DoesNotContain(orders, o => o.GetProperty("orderNumber").GetString() == drafted.OrderNumber);
    }

    // ── Candidates ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Candidates_SayWhoFits_AndWhyTheOthersDont()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var fits = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        var small = await AddVehicleAsync(VehicleType.Light5t, 5);
        var driver = await CreateDriverAsync(factory);
        var noExpiry = await CreateDriverAsync(factory, noExpiry: true);
        var lightLorry = await CreateDriverAsync(factory, LicenceClass.LightLorry);
        var mechanic = await CreateMechanicAsync(factory);
        using var client = Coordinator();

        var body = await GetJsonAsync(client, $"/api/trips/candidates?orderNumber={order.OrderNumber}");

        Assert.Equal("heavy-9", body.GetProperty("requiredVehicleType").GetString());
        Assert.Equal(60, body.GetProperty("turnaroundMinutes").GetInt32());
        AssertCandidate(body, "vehicles", "vehicleId", fits.Id, available: true);
        AssertCandidate(body, "vehicles", "vehicleId", small.Id, available: false, "vehicle-type-too-small", "over-capacity");
        AssertCandidate(body, "drivers", "userId", driver, available: true);
        AssertCandidate(body, "drivers", "userId", noExpiry, available: false, "licence-expiry-unknown");
        AssertCandidate(body, "drivers", "userId", lightLorry, available: false, "licence-class");
        AssertCandidate(body, "mechanics", "userId", mechanic, available: true);
    }

    [Fact]
    public async Task Candidates_ShowWhoIsAlreadyBooked_WithTheClashingTrip()
    {
        var first = await TripsTestHelpers.CreateOrderAsync(factory);
        var second = await TripsTestHelpers.CreateOrderAsync(factory);
        var (vehicle, driver, mechanic) = await TeamAsync();
        using var client = Coordinator();
        var created = await ReadCreatedAsync(await CreateAsync(client, Assigned(first.OrderNumber, vehicle, driver, mechanic)));

        var body = await GetJsonAsync(client, $"/api/trips/candidates?orderNumber={second.OrderNumber}");

        var tripNumber = created.GetProperty("tripNumber").GetString();
        var vehicleRow = AssertCandidate(body, "vehicles", "vehicleId", vehicle.Id, available: false, "booked");
        Assert.Equal([tripNumber], vehicleRow.GetProperty("conflictingTrips").EnumerateArray().Select(t => t.GetString()));
        AssertCandidate(body, "drivers", "userId", driver, available: false, "booked");
        var mechanicRow = AssertCandidate(body, "mechanics", "userId", mechanic, available: true);
        Assert.Equal(1, mechanicRow.GetProperty("overlappingTrips").GetInt32());
        Assert.Equal(3, mechanicRow.GetProperty("maxTrips").GetInt32());
    }

    [Fact]
    public async Task Candidates_ForAnOrderThatIsNotReady_Is409()
    {
        var unpaid = await TripsTestHelpers.CreateOrderAsync(factory, paid: false);
        using var client = Coordinator();

        using var response = await client.GetAsync($"/api/trips/candidates?orderNumber={unpaid.OrderNumber}");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.order_not_ready");
    }

    // ── Create ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Create_WithATeam_AssignsTheTrip_SchedulesTheOrder_AndNotifiesEveryone()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var (vehicle, driver, mechanic) = await TeamAsync();
        using var client = Coordinator();

        using var response = await CreateAsync(client,
            Assigned(order.OrderNumber, vehicle, driver, mechanic) with { note = "Call Dilini at the gate." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadCreatedAsync(response);
        var tripNumber = body.GetProperty("tripNumber").GetString()!;
        Assert.Equal($"/api/trips/{tripNumber}", response.Headers.Location?.ToString());
        Assert.Equal("assigned", body.GetProperty("status").GetString());
        Assert.Equal("Nugegoda → Kurunegala", body.GetProperty("route").GetString());
        Assert.Equal(vehicle.Plate, body.GetProperty("vehicle").GetProperty("plate").GetString());
        Assert.Equal("Call Dilini at the gate.", body.GetProperty("note").GetString());
        Assert.Equal(["driver", "mechanic", "customer"],
            body.GetProperty("notified").EnumerateArray().Select(n => n.GetProperty("role").GetString()));

        await using var scope = factory.Services.CreateAsyncScope();
        var trip = await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AsNoTracking()
            .Include(t => t.Assignments)
            .SingleAsync(t => t.TripNumber == tripNumber);
        Assert.Equal(TripStatus.Assigned, trip.Status);
        Assert.Equal(driver, trip.DriverUserId);
        Assert.Single(trip.Assignments);

        var savedOrder = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.TripScheduled, savedOrder.Status);
        Assert.Equal(tripNumber, savedOrder.TripNumber);

        var recipients = await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications.AsNoTracking()
            .Where(n => n.RecipientUserId == driver || n.RecipientUserId == mechanic || n.RecipientUserId == order.CustomerUserId)
            .Select(n => new { n.RecipientUserId, n.Title })
            .ToListAsync();
        Assert.Contains(recipients, n => n.RecipientUserId == driver && n.Title == $"New trip assigned · {tripNumber}");
        Assert.Contains(recipients, n => n.RecipientUserId == mechanic);
        Assert.Contains(recipients, n => n.RecipientUserId == order.CustomerUserId && n.Title.Contains(order.OrderNumber, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_WithoutATeam_SavesADraft_AndLeavesTheOrderAccepted()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();

        using var response = await CreateAsync(client, new { orderNumber = order.OrderNumber });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadCreatedAsync(response);
        Assert.Equal("draft", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("vehicle").ValueKind);
        Assert.Empty(body.GetProperty("notified").EnumerateArray());

        await using var scope = factory.Services.CreateAsyncScope();
        var savedOrder = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.Accepted, savedOrder.Status);
    }

    [Fact]
    public async Task Create_ASecondTripForTheSameOrder_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();
        (await CreateAsync(client, new { orderNumber = order.OrderNumber })).EnsureSuccessStatusCode();

        using var response = await CreateAsync(client, new { orderNumber = order.OrderNumber });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.order_not_ready");
    }

    [Fact]
    public async Task Create_ForAnUnpaidOrder_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory, paid: false);
        using var client = Coordinator();

        using var response = await CreateAsync(client, new { orderNumber = order.OrderNumber });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.order_not_ready");
    }

    [Fact]
    public async Task Create_WithADriverAlreadyOnAnOverlappingTrip_Is409_AndChangesNothing()
    {
        var first = await TripsTestHelpers.CreateOrderAsync(factory);
        var second = await TripsTestHelpers.CreateOrderAsync(factory);
        var (vehicle, driver, mechanic) = await TeamAsync();
        var otherVehicle = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        using var client = Coordinator();
        (await CreateAsync(client, Assigned(first.OrderNumber, vehicle, driver, mechanic))).EnsureSuccessStatusCode();

        using var response = await CreateAsync(client, Assigned(second.OrderNumber, otherVehicle, driver, mechanic));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.driver_unavailable");
        Assert.Single(problem.GetProperty("conflictingTrips").EnumerateArray());
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AnyAsync(t => t.OrderId == second.Id));
        var savedOrder = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .SingleAsync(o => o.Id == second.Id);
        Assert.Equal(OrderStatus.Accepted, savedOrder.Status);
    }

    [Fact]
    public async Task Create_RespectsTheOneHourTurnaround()
    {
        var first = await TripsTestHelpers.CreateOrderAsync(factory);
        var second = await TripsTestHelpers.CreateOrderAsync(factory);
        var third = await TripsTestHelpers.CreateOrderAsync(factory);
        var (vehicle, driver, mechanic) = await TeamAsync();
        var start = new DateTimeOffset(DateTime.UtcNow.AddDays(3).Date, TimeSpan.Zero).AddHours(3);
        using var client = Coordinator();
        (await CreateAsync(client, Assigned(first.OrderNumber, vehicle, driver, mechanic) with
        {
            plannedStart = start, plannedEnd = start.AddHours(4),
        })).EnsureSuccessStatusCode();

        // 30 minutes after the first trip ends: inside the buffer.
        using var tooSoon = await CreateAsync(client, Assigned(second.OrderNumber, vehicle, driver, mechanic) with
        {
            plannedStart = start.AddHours(4.5), plannedEnd = start.AddHours(8),
        });
        await AssertProblemAsync(tooSoon, HttpStatusCode.Conflict, "trips.vehicle_unavailable");

        // An hour after: free again.
        using var afterBuffer = await CreateAsync(client, Assigned(third.OrderNumber, vehicle, driver, mechanic) with
        {
            plannedStart = start.AddHours(5), plannedEnd = start.AddHours(8),
        });
        Assert.Equal(HttpStatusCode.Created, afterBuffer.StatusCode);
    }

    [Fact]
    public async Task Create_WithADriverWhoseLicenceExpiryIsUnknown_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var vehicle = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        var driver = await CreateDriverAsync(factory, noExpiry: true);
        var mechanic = await CreateMechanicAsync(factory);
        using var client = Coordinator();

        using var response = await CreateAsync(client, Assigned(order.OrderNumber, vehicle, driver, mechanic));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.licence_not_valid");
        Assert.Contains("licence-expiry-unknown", problem.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task Create_WithAVehicleSmallerThanQuoted_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var vehicle = await AddVehicleAsync(VehicleType.Light5t, 5);
        using var client = Coordinator();

        using var response = await CreateAsync(client,
            Assigned(order.OrderNumber, vehicle, await CreateDriverAsync(factory), await CreateMechanicAsync(factory)));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.vehicle_too_small");
    }

    [Fact]
    public async Task Create_WithAVehicleUnderMaintenance_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var vehicle = await AddVehicleAsync(VehicleType.Heavy9t, 9, VehicleStatus.UnderMaintenance);
        using var client = Coordinator();

        using var response = await CreateAsync(client,
            Assigned(order.OrderNumber, vehicle, await CreateDriverAsync(factory), await CreateMechanicAsync(factory)));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.vehicle_unavailable");
    }

    [Fact]
    public async Task Create_WithADeactivatedMechanic_OrADriverAsMechanic_Is409()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var vehicle = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        var driver = await CreateDriverAsync(factory);
        using var client = Coordinator();

        using var inactive = await CreateAsync(client,
            Assigned(order.OrderNumber, vehicle, driver, await CreateMechanicAsync(factory, active: false)));
        using var notAMechanic = await CreateAsync(client,
            Assigned(order.OrderNumber, vehicle, driver, await CreateDriverAsync(factory)));

        await AssertProblemAsync(inactive, HttpStatusCode.Conflict, "trips.mechanic_unavailable");
        await AssertProblemAsync(notAMechanic, HttpStatusCode.Conflict, "trips.mechanic_unavailable");
    }

    [Fact]
    public async Task Create_AMechanicSupportsAtMostThreeOverlappingTrips()
    {
        var mechanic = await CreateMechanicAsync(factory);
        using var client = Coordinator();
        for (var i = 0; i < 3; i++)
        {
            var order = await TripsTestHelpers.CreateOrderAsync(factory);
            var vehicle = await AddVehicleAsync(VehicleType.Heavy9t, 9);
            (await CreateAsync(client, Assigned(order.OrderNumber, vehicle, await CreateDriverAsync(factory), mechanic)))
                .EnsureSuccessStatusCode();
        }

        var fourth = await TripsTestHelpers.CreateOrderAsync(factory);
        using var response = await CreateAsync(client,
            Assigned(fourth.OrderNumber, await AddVehicleAsync(VehicleType.Heavy9t, 9), await CreateDriverAsync(factory), mechanic));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.mechanic_unavailable");
        Assert.Equal(3, problem.GetProperty("conflictingTrips").GetArrayLength());
    }

    [Fact]
    public async Task Create_TwoCoordinatorsBookingTheSameDriverAtOnce_OnlyOneWins()
    {
        var first = await TripsTestHelpers.CreateOrderAsync(factory);
        var second = await TripsTestHelpers.CreateOrderAsync(factory);
        var driver = await CreateDriverAsync(factory);
        var vehicleA = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        var vehicleB = await AddVehicleAsync(VehicleType.Heavy9t, 9);
        var mechanicA = await CreateMechanicAsync(factory);
        var mechanicB = await CreateMechanicAsync(factory);
        using var coordinatorA = Coordinator();
        using var coordinatorB = Coordinator();

        var responses = await Task.WhenAll(
            CreateAsync(coordinatorA, Assigned(first.OrderNumber, vehicleA, driver, mechanicA)),
            CreateAsync(coordinatorB, Assigned(second.OrderNumber, vehicleB, driver, mechanicB)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(loser, HttpStatusCode.Conflict, "trips.driver_unavailable");

        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips
            .CountAsync(t => t.DriverUserId == driver && t.Status == TripStatus.Assigned));
    }

    [Fact]
    public async Task Create_RefusesInvalidInput_WithFieldErrors()
    {
        using var client = Coordinator();

        using var response = await CreateAsync(client, new { orderNumber = "ORD-1", vehicleId = Guid.NewGuid() });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("vehicleId", out _));
    }

    [Fact]
    public async Task Create_WithAnUnknownVehicle_Is404()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();

        using var response = await CreateAsync(client, new
        {
            orderNumber = order.OrderNumber,
            vehicleId = Guid.NewGuid(),
            driverUserId = await CreateDriverAsync(factory),
            mechanicUserId = await CreateMechanicAsync(factory),
        });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "fleet.vehicle_not_found");
    }

    // ── Access ────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    [InlineData(FleetSyncRoles.Driver)]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    public async Task EveryEndpoint_IsForCoordinatorsOnly(string role)
    {
        using var client = ClientFor(factory, role);

        using var ready = await client.GetAsync("/api/trips/ready-orders");
        using var candidates = await client.GetAsync("/api/trips/candidates?orderNumber=ORD-1");
        using var create = await CreateAsync(client, new { orderNumber = "ORD-1" });

        Assert.Equal(HttpStatusCode.Forbidden, ready.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, candidates.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Endpoints_NeedASignedInUser()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/trips/ready-orders");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private sealed record CreateBody(
        string orderNumber, Guid? vehicleId, Guid? driverUserId, Guid? mechanicUserId,
        DateTimeOffset? plannedStart = null, DateTimeOffset? plannedEnd = null, string? note = null);

    private static CreateBody Assigned(string orderNumber, Vehicle vehicle, Guid driver, Guid mechanic) =>
        new(orderNumber, vehicle.Id, driver, mechanic);

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/trips", body);

    private async Task<(Vehicle Vehicle, Guid Driver, Guid Mechanic)> TeamAsync() =>
        (await AddVehicleAsync(VehicleType.Heavy9t, 9), await CreateDriverAsync(factory), await CreateMechanicAsync(factory));

    private async Task<Vehicle> AddVehicleAsync(
        VehicleType type, decimal capacityTonnes, VehicleStatus status = VehicleStatus.Available)
    {
        var vehicle = Vehicle.Register(
            $"T{Random.Shared.Next(100, 999)} TC-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Forward", type,
            capacityTonnes, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        vehicle.ChangeStatus(status);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private static async Task<JsonElement> ReadCreatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"Expected {status}, got {response.StatusCode}: {text}");
        var problem = JsonDocument.Parse(text).RootElement;
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
        return problem;
    }

    private static JsonElement AssertCandidate(
        JsonElement body, string list, string idField, Guid id, bool available, params string[] reasons)
    {
        var row = body.GetProperty(list).EnumerateArray().Single(c => c.GetProperty(idField).GetGuid() == id);
        Assert.Equal(available, row.GetProperty("available").GetBoolean());
        Assert.Equal(reasons.Order(), row.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!).Order());
        return row;
    }
}
