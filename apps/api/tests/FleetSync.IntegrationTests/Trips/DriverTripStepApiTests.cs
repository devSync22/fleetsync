using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Infrastructure.Security;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// KAN-310 driver steps against PostgreSQL: start → pickup → complete with the odometer readings, the order and the
/// coordinator's notification; every out-of-order step; the odometer rules; ownership and roles; idempotent repeats.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class DriverTripStepApiTests(AuthApiFactory factory)
{
    private const int VehicleKm = 50_000;

    // ── The whole flow ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Start_Pickup_Complete_RecordsReadingsMovesTheOrderAndTellsTheCoordinator()
    {
        var (trip, driver, coordinator, vehicle, orderId) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        var started = await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_120 });
        Assert.Equal("in-progress", started.GetProperty("status").GetString());
        Assert.Equal("started", started.GetProperty("stage").GetString());
        Assert.Equal(50_120, started.GetProperty("startOdometerKm").GetInt32());
        Assert.Equal(JsonValueKind.String, started.GetProperty("startedAt").ValueKind);
        Assert.Equal(OrderStatus.InProgress, await OrderStatusAsync(orderId));

        var pickedUp = await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm());
        Assert.Equal("picked-up", pickedUp.GetProperty("stage").GetString());
        Assert.Equal(JsonValueKind.String, pickedUp.GetProperty("cargoPickedUpAt").ValueKind);
        await DeliverAsync(client, trip);

        var completed = await PostOkAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_216 });
        Assert.Equal("completed", completed.GetProperty("status").GetString());
        Assert.Equal(50_216, completed.GetProperty("endOdometerKm").GetInt32());
        Assert.Equal(JsonValueKind.String, completed.GetProperty("completedAt").ValueKind);
        Assert.Equal(OrderStatus.Completed, await OrderStatusAsync(orderId));

        await using var scope = factory.Services.CreateAsyncScope();
        var readings = await scope.ServiceProvider.GetRequiredService<FleetDbContext>().OdometerReadings.AsNoTracking()
            .Where(r => r.VehicleId == vehicle && r.RecordedByUserId == driver)
            .OrderBy(r => r.ValueKm)
            .Select(r => new { r.ValueKm, r.Source })
            .ToListAsync();
        Assert.Equal([(50_120, OdometerSource.TripStart), (50_216, OdometerSource.TripEnd)],
            readings.Select(r => (r.ValueKm, r.Source)));

        var notified = await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications.AsNoTracking()
            .Where(n => n.RecipientUserId == coordinator)
            .Select(n => n.Title)
            .ToListAsync();
        Assert.Contains($"Trip started · {trip}", notified);
        Assert.Contains($"Cargo picked up · {trip}", notified);
        Assert.Contains($"Trip completed · {trip}", notified);
    }

    // ── State machine ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task StepsOutOfOrder_Are409InvalidStep_WithTheCurrentStage()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        // Assigned: pickup and complete are refused.
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/pickup", PickupForm()),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "not-started");
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_300 }),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "not-started");

        // Started: complete is refused (pickup comes first).
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_300 }),
            HttpStatusCode.Conflict, "trips.invalid_step", stage: "started");
    }

    [Fact]
    public async Task ADraftTrip_CantBeStarted()
    {
        var driver = await CreateDriverAsync(factory);
        var trip = await SaveTripAsync(driver, Today(), assign: false);
        using var client = DriverClient(driver);

        // A draft has no driver yet, so it isn't "my" trip.
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/start", new { startOdometerKm = 1 }),
            HttpStatusCode.NotFound, "trips.not_found");
    }

    [Fact]
    public async Task ACancelledTrip_RefusesEveryStep_WithTripsCancelled()
    {
        var driver = await CreateDriverAsync(factory);
        var trip = await SaveTripAsync(driver, Today(), progress: t => t.Cancel(Guid.CreateVersion7(), "Postponed", DateTimeOffset.UtcNow));
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/start", new { startOdometerKm = VehicleKm }),
            HttpStatusCode.Conflict, "trips.cancelled");
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/pickup", PickupForm()),
            HttpStatusCode.Conflict, "trips.cancelled");
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/complete", new { endOdometerKm = 60_000 }),
            HttpStatusCode.Conflict, "trips.cancelled");
    }

    [Fact]
    public async Task ACompletedTrip_RefusesANewStartReading()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_010 });
        await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm());
        await DeliverAsync(client, trip);
        await PostOkAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_100 });

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_200 }),
            HttpStatusCode.Conflict, "trips.invalid_step");
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = 50_150 }),
            HttpStatusCode.Conflict, "trips.invalid_step");
    }

    [Fact]
    public async Task Start_OnAnotherDay_Is409NotToday()
    {
        var driver = await CreateDriverAsync(factory);
        var vehicle = await AddVehicleAsync();
        var trip = await SaveTripAsync(driver, Today().AddDays(2), vehicle: vehicle);
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip.TripNumber}/start", new { startOdometerKm = VehicleKm }),
            HttpStatusCode.Conflict, "trips.not_today");
    }

    // ── Odometer rules ────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(49_999, "trips.odometer_below_last")]
    [InlineData(52_001, "trips.odometer_jump_too_large")]
    public async Task Start_ReadingOutsideTheVehiclesRange_Is400_AndChangesNothing(int km, string errorCode)
    {
        var (trip, driver, _, vehicle, orderId) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = km }),
            HttpStatusCode.BadRequest, errorCode);

        var unchanged = await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });
        Assert.Equal(VehicleKm, unchanged.GetProperty("startOdometerKm").GetInt32());
        Assert.Equal(OrderStatus.InProgress, await OrderStatusAsync(orderId));
        Assert.Equal(1, await ReadingCountAsync(vehicle));
    }

    [Theory]
    [InlineData(50_100, "trips.odometer_not_above_start")]
    [InlineData(50_050, "trips.odometer_not_above_start")]
    [InlineData(52_101, "trips.odometer_jump_too_large")]
    public async Task Complete_ReadingOutsideTheTripsRange_Is400(int km, string errorCode)
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_100 });
        await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm());
        await DeliverAsync(client, trip);

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/complete", new { endOdometerKm = km }),
            HttpStatusCode.BadRequest, errorCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"startOdometerKm\":0}")]
    [InlineData("{\"startOdometerKm\":10000000}")]
    public async Task Start_WithoutAValidReading_Is400ValidationFailed(string body)
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        await AssertProblemAsync(await client.PostAsync($"/api/trips/{trip}/start", content),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task Pickup_WithBadFields_Is400ValidationFailed()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        await AssertProblemAsync(
            await PostAsync(client, $"/api/trips/{trip}/pickup", PickupForm(handedOverBy: "S", condition: "lost", seal: "<script>")),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task Pickup_WithoutTheOptionalSeal_Succeeds_AndWithoutFields_Is400()
    {
        var (trip, driver, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);
        await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm });

        // Only the optional field: the required ones are missing, which is a validation error, not a 500.
        await AssertProblemAsync(
            await PostAsync(client, $"/api/trips/{trip}/pickup", new MultipartFormDataContent { { new StringContent("SL-1"), "sealNumber" } }),
            HttpStatusCode.BadRequest, "validation_failed");

        var pickedUp = await PostOkAsync(client, $"/api/trips/{trip}/pickup", new MultipartFormDataContent
        {
            { new StringContent("Sunil (stores)"), "handedOverBy" },
            { new StringContent("fewer-than-ordered"), "cargoCondition" },
        });
        Assert.Equal("picked-up", pickedUp.GetProperty("stage").GetString());
    }

    // ── Ownership and roles ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnotherDriversTrip_Is404_AndUntouched()
    {
        var (trip, _, _, _, _) = await ScheduledTripAsync();
        using var client = DriverClient(await CreateDriverAsync(factory));

        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = VehicleKm }),
            HttpStatusCode.NotFound, "trips.not_found");

        await using var scope = factory.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AsNoTracking()
            .SingleAsync(t => t.TripNumber == trip);
        Assert.Equal(TripStatus.Assigned, saved.Status);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    public async Task Steps_AreForDriversOnly(string role)
    {
        using var client = ClientFor(factory, role);

        // Each step with its real content type: a JSON body on the multipart pickup is refused by routing (415) first.
        foreach (var (step, body) in new (string, object)[]
                 {
                     ("start", new { startOdometerKm = 1 }), ("pickup", PickupForm()), ("complete", new { endOdometerKm = 2 }),
                 })
        {
            using var response = await PostAsync(client, $"/api/trips/TRP-1/{step}", body);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task Steps_NeedASignedInUser()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/trips/TRP-1/start", new { startOdometerKm = 1 });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Idempotency ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task RepeatingAStep_ReturnsTheCurrentTrip_WithoutASecondReadingOrNotification()
    {
        var (trip, driver, coordinator, vehicle, _) = await ScheduledTripAsync();
        using var client = DriverClient(driver);

        var first = await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_010 });
        var again = await PostOkAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_010 });
        await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm());
        var pickupAgain = await PostOkAsync(client, $"/api/trips/{trip}/pickup", PickupForm(handedOverBy: "Someone else"));

        Assert.Equal(first.GetProperty("startedAt").GetString(), again.GetProperty("startedAt").GetString());
        Assert.Equal("picked-up", pickupAgain.GetProperty("stage").GetString());
        Assert.Equal(1, await ReadingCountAsync(vehicle));
        Assert.Equal(1, await NotificationCountAsync(coordinator, $"Trip started · {trip}"));

        // The same step with a different reading isn't a repeat: it is refused, not silently ignored.
        await AssertProblemAsync(await PostAsync(client, $"/api/trips/{trip}/start", new { startOdometerKm = 50_020 }),
            HttpStatusCode.Conflict, "trips.invalid_step");
    }

    [Fact]
    public async Task TwoIdenticalStartsAtOnce_BothSucceed_AndRecordOneReading()
    {
        var (trip, driver, _, vehicle, _) = await ScheduledTripAsync();
        using var first = DriverClient(driver);
        using var second = DriverClient(driver);

        var responses = await Task.WhenAll(
            PostAsync(first, $"/api/trips/{trip}/start", new { startOdometerKm = 50_010 }),
            PostAsync(second, $"/api/trips/{trip}/start", new { startOdometerKm = 50_010 }));

        foreach (var response in responses)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
            response.Dispose();
        }

        Assert.Equal(1, await ReadingCountAsync(vehicle));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private static DateTimeOffset Today()
    {
        // An hour from now keeps the trip on today's Sri Lankan date unless the test runs right before midnight.
        var now = DateTimeOffset.UtcNow;
        var inAnHour = now.AddHours(1);
        return LocalTime.DayOf(inAnHour) == LocalTime.DayOf(now) ? inAnHour : now;
    }

    /// <summary>An assigned trip for today with a real vehicle (50,000 km), coordinator, and a trip-scheduled order.</summary>
    private async Task<(string Trip, Guid Driver, Guid Coordinator, Guid Vehicle, Guid OrderId)> ScheduledTripAsync()
    {
        var driver = await CreateDriverAsync(factory);
        var coordinator = await CreateCoordinatorAsync(factory);
        var vehicle = await AddVehicleAsync();
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var trip = await SaveTripAsync(driver, Today(), coordinator: coordinator, vehicle: vehicle, orderId: order.Id,
            orderNumber: order.OrderNumber);

        await using var scope = factory.Services.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        var saved = await orders.Orders.SingleAsync(o => o.Id == order.Id);
        saved.ScheduleTrip(trip.Id, trip.TripNumber, coordinator, DateTimeOffset.UtcNow);
        await orders.SaveChangesAsync();

        return (trip.TripNumber, driver, coordinator, vehicle, order.Id);
    }

    private async Task<Trip> SaveTripAsync(
        Guid driver, DateTimeOffset start, Guid? coordinator = null, Guid? vehicle = null, Guid? orderId = null,
        string? orderNumber = null, bool assign = true, Action<Trip>? progress = null)
    {
        var order = new TripOrder(
            orderId ?? Guid.CreateVersion7(), orderNumber ?? $"ORD-T{Random.Shared.Next(10_000_000, 99_999_999)}",
            "Lanka Tiles",
            new TripStop("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "0772145590"),
            new TripStop("Kurunegala Distribution Yard", "Kurunegala"),
            start, start.AddHours(5), new TripCargo("pallets", "Ceramic tiles", 6200, 12), 96, VehicleType.Heavy9t);
        var coordinatorId = coordinator ?? Guid.CreateVersion7();
        var created = start.AddDays(-3);
        var trip = Trip.Create($"TRP-T{Random.Shared.Next(10_000_000, 99_999_999)}", order, start, start.AddHours(5),
            coordinatorId, null, created);
        if (assign)
        {
            trip.Assign(vehicle ?? Guid.CreateVersion7(), driver, Guid.CreateVersion7(), coordinatorId, null, created);
        }

        progress?.Invoke(trip);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
        return trip;
    }

    private async Task<Guid> AddVehicleAsync()
    {
        var vehicle = Vehicle.Register(
            $"S{Random.Shared.Next(100, 999)} ST-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Forward", VehicleType.Heavy9t,
            9m, "Colombo depot", VehicleKm, null, DateTimeOffset.UtcNow);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    }

    private async Task<OrderStatus> OrderStatusAsync(Guid orderId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
    }

    /// <summary>Readings recorded by drivers (the registration reading has no user).</summary>
    private async Task<int> ReadingCountAsync(Guid vehicle)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FleetDbContext>().OdometerReadings.AsNoTracking()
            .CountAsync(r => r.VehicleId == vehicle && r.Source != OdometerSource.Manual);
    }

    private async Task<int> NotificationCountAsync(Guid recipient, string title)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications.AsNoTracking()
            .CountAsync(n => n.RecipientUserId == recipient && n.Title == title);
    }

    private static MultipartFormDataContent PickupForm(
        string handedOverBy = "Sunil (stores)", string condition = "all-loaded", string seal = "SL-4471") =>
        new()
        {
            { new StringContent(handedOverBy), "handedOverBy" },
            { new StringContent(condition), "cargoCondition" },
            { new StringContent(seal), "sealNumber" },
        };

    private HttpClient DriverClient(Guid userId)
    {
        var issuer = factory.Services.GetRequiredService<AccessTokenIssuer>();
        var user = new ApplicationUser { Id = userId, Email = "driver@example.com", FullName = "Test Driver" };
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", issuer.Issue(user, [FleetSyncRoles.Driver]).Token);
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object body) =>
        body is HttpContent content ? client.PostAsync(url, content) : client.PostAsJsonAsync(url, body);

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string url, object body)
    {
        using var response = await PostAsync(client, url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string errorCode, string? stage = null)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(status == response.StatusCode, $"Expected {status}, got {response.StatusCode}: {text}");
            var problem = JsonDocument.Parse(text).RootElement;
            Assert.True(problem.TryGetProperty("errorCode", out _), text);
            Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
            // RFC 9457: "status" is the HTTP status; the trip's own status must not overwrite it.
            Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
            if (stage is not null)
            {
                Assert.Equal(stage, problem.GetProperty("stage").GetString());
                Assert.Equal(JsonValueKind.String, problem.GetProperty("tripStatus").ValueKind);
            }
        }
    }
}
