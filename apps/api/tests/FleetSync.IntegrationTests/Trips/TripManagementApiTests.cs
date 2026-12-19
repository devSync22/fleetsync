using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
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
/// Slice 3 against PostgreSQL: the Trips list, attention, details, assigning a draft, reassigning (with history and
/// notifications) and cancelling (DI-06), plus coordinator-only access.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TripManagementApiTests(AuthApiFactory factory)
{
    private HttpClient Coordinator() => ClientFor(factory, FleetSyncRoles.Coordinator);

    // ── List and attention ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task List_FindsTheTripBySearch_WithNamesPlateAndCounts()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        using var client = Coordinator();

        var body = await GetJsonAsync(client, $"/api/trips?search={order.OrderNumber.ToLowerInvariant()}");

        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(tripNumber, item.GetProperty("tripNumber").GetString());
        Assert.Equal("assigned", item.GetProperty("status").GetString());
        Assert.Equal("not-started", item.GetProperty("stage").GetString());
        Assert.Equal(team.Vehicle.Plate, item.GetProperty("vehicle").GetProperty("plate").GetString());
        Assert.Equal(team.DriverName, item.GetProperty("driver").GetProperty("name").GetString());
        Assert.False(item.GetProperty("notStartedOnTime").GetBoolean());
        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, body.GetProperty("counts").GetProperty("assigned").GetInt32());
        Assert.Equal(1, body.GetProperty("counts").GetProperty("all").GetInt32());

        var inProgress = await GetJsonAsync(client, $"/api/trips?search={order.OrderNumber}&status=in-progress");
        Assert.Empty(inProgress.GetProperty("items").EnumerateArray());
        Assert.Equal(1, inProgress.GetProperty("counts").GetProperty("all").GetInt32());
    }

    [Fact]
    public async Task List_RefusesAnUnknownStatusOrPageSize()
    {
        using var client = Coordinator();

        using var status = await client.GetAsync("/api/trips?status=started");
        using var size = await client.GetAsync("/api/trips?pageSize=500");

        await AssertProblemAsync(status, HttpStatusCode.BadRequest, "validation_failed");
        await AssertProblemAsync(size, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task ALateAssignedTrip_IsFlaggedAndNeedsAttention()
    {
        var team = await TeamAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        var (order, tripNumber) = await CreateAssignedAsync(team, start, start.AddHours(5));
        using var client = Coordinator();

        var list = await GetJsonAsync(client, $"/api/trips?search={order.OrderNumber}");
        var attention = await GetJsonAsync(client, "/api/trips/attention");

        Assert.True(Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("notStartedOnTime").GetBoolean());
        var item = attention.GetProperty("attention").EnumerateArray()
            .Single(a => a.GetProperty("tripNumber").GetString() == tripNumber);
        Assert.Equal("not-started", item.GetProperty("kind").GetString());
        Assert.Contains(team.DriverName, item.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Attention_ShowsADeliveredTripWithoutEndOdometer_AndTheDriverUpdate()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver, deliver: true);
        using var client = Coordinator();

        var attention = await GetJsonAsync(client, "/api/trips/attention");

        Assert.Contains(attention.GetProperty("attention").EnumerateArray(), a =>
            a.GetProperty("tripNumber").GetString() == tripNumber && a.GetProperty("kind").GetString() == "odometer-missing");
        Assert.Contains(attention.GetProperty("driverUpdates").EnumerateArray(), u =>
            u.GetProperty("tripNumber").GetString() == tripNumber
            && u.GetProperty("action").GetString() == "started"
            && u.GetProperty("driverName").GetString() == team.DriverName);
    }

    [Fact]
    public async Task Attention_CountsTripsCompletedToday()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        using var client = Coordinator();
        var before = (await GetJsonAsync(client, "/api/trips/attention")).GetProperty("completedToday").GetInt32();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var trip = await db.Trips.SingleAsync(t => t.TripNumber == tripNumber);
            var now = DateTimeOffset.UtcNow.AddMinutes(-10);
            trip.Start(team.Driver, 50_100, now);
            trip.RecordPickup(team.Driver, "Dilini Perera", PickupCargoCondition.AllLoaded, null, now.AddMinutes(1));
            trip.RecordDelivery(team.Driver, now.AddMinutes(2));
            trip.Complete(team.Driver, 50_300, now.AddMinutes(3));
            await db.SaveChangesAsync();
        }

        var after = (await GetJsonAsync(client, "/api/trips/attention")).GetProperty("completedToday").GetInt32();

        Assert.Equal(before + 1, after);
    }

    // ── Details ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Details_ShowTheOrderPeopleHistoryAndActivity()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        using var client = Coordinator();

        var body = await GetJsonAsync(client, $"/api/trips/{tripNumber.ToLowerInvariant()}");

        Assert.Equal(tripNumber, body.GetProperty("tripNumber").GetString());
        var orderPart = body.GetProperty("order");
        Assert.Equal(order.OrderNumber, orderPart.GetProperty("orderNumber").GetString());
        Assert.Equal("trip-scheduled", orderPart.GetProperty("orderStatus").GetString());
        Assert.Equal("paid", orderPart.GetProperty("paymentStatus").GetString());
        Assert.Equal(20160m, orderPart.GetProperty("quotedTotal").GetDecimal());
        Assert.Equal("Dilini Perera", orderPart.GetProperty("contactName").GetString());
        Assert.Equal(team.Vehicle.Plate, body.GetProperty("vehicle").GetProperty("plate").GetString());
        Assert.Equal("heavy", body.GetProperty("driver").GetProperty("licenceClass").GetString());
        Assert.Equal(team.MechanicName, body.GetProperty("mechanic").GetProperty("name").GetString());
        Assert.Equal("Nugegoda", body.GetProperty("pickup").GetProperty("city").GetString());
        Assert.True(body.GetProperty("canBeChanged").GetBoolean());
        Assert.True(body.GetProperty("canBeCancelled").GetBoolean());
        Assert.Single(body.GetProperty("assignments").EnumerateArray());
        Assert.Equal(["assigned", "created"],
            body.GetProperty("activity").EnumerateArray().Select(a => a.GetProperty("type").GetString()));
    }

    [Fact]
    public async Task Details_OfAnUnknownTrip_Is404()
    {
        using var client = Coordinator();

        using var response = await client.GetAsync("/api/trips/TRP-0000001");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "trips.not_found");
    }

    // ── Assign and reassign ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AssigningADraft_SchedulesTheOrder_AndNotifiesTheTeam()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();
        var draft = await ReadJsonAsync(await client.PostAsJsonAsync("/api/trips", new { orderNumber = order.OrderNumber }), HttpStatusCode.Created);
        var tripNumber = draft.GetProperty("tripNumber").GetString()!;
        var team = await TeamAsync();

        using var response = await AssignAsync(client, tripNumber, team);

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal("assigned", body.GetProperty("status").GetString());
        Assert.Equal("trip-scheduled", body.GetProperty("order").GetProperty("orderStatus").GetString());
        Assert.True(await HasNotificationAsync(team.Driver, $"New trip assigned · {tripNumber}"));
        Assert.True(await HasNotificationAsync(order.CustomerUserId, $"Your trip is scheduled · {order.OrderNumber}"));
    }

    [Fact]
    public async Task Reassigning_NeedsAReason()
    {
        var (_, tripNumber) = await CreateAssignedAsync(await TeamAsync());
        using var client = Coordinator();

        using var response = await AssignAsync(client, tripNumber, await TeamAsync());

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "trips.reason_required");
    }

    [Fact]
    public async Task Reassigning_KeepsTheHistory_AndTellsTheOldAndNewPeople()
    {
        var first = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(first);
        var second = await TeamAsync();
        using var client = Coordinator();

        using var response = await AssignAsync(client, tripNumber, second, reason: "Driver is sick");

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal(second.DriverName, body.GetProperty("driver").GetProperty("name").GetString());
        var history = body.GetProperty("assignments").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.NotEqual(JsonValueKind.Null, history[0].GetProperty("endedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, history[1].GetProperty("endedAt").ValueKind);
        Assert.Equal("Driver is sick", history[1].GetProperty("reason").GetString());
        Assert.Equal("reassigned", body.GetProperty("activity")[0].GetProperty("type").GetString());
        Assert.True(await HasNotificationAsync(second.Driver, $"Trip updated · {tripNumber}"));
        Assert.True(await HasNotificationAsync(first.Driver, $"Removed from trip · {tripNumber}"));
    }

    [Fact]
    public async Task Reassigning_WithTheSamePeopleAndNewTimes_ReschedulesWithoutClashingWithItself()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        var start = DateTimeOffset.UtcNow.AddDays(4);
        using var client = Coordinator();

        using var response = await AssignAsync(client, tripNumber, team, "Customer moved the pickup", start, start.AddHours(6));

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal(start.ToUnixTimeSeconds(), body.GetProperty("plannedStart").GetDateTimeOffset().ToUnixTimeSeconds());
        Assert.Contains("rescheduled", body.GetProperty("activity").EnumerateArray().Select(a => a.GetProperty("type").GetString()));
    }

    [Fact]
    public async Task Reassigning_ToADriverOnAnOverlappingTrip_Is409()
    {
        var busy = await TeamAsync();
        await CreateAssignedAsync(busy);
        var (_, tripNumber) = await CreateAssignedAsync(await TeamAsync());
        using var client = Coordinator();

        using var response = await AssignAsync(client, tripNumber,
            busy with { Vehicle = await AddVehicleAsync(), Mechanic = await CreateMechanicAsync(factory) }, reason: "Swap");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.driver_unavailable");
    }

    [Fact]
    public async Task Reassigning_AfterTheDriverStarted_Is409()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver);
        using var client = Coordinator();

        using var response = await AssignAsync(client, tripNumber, await TeamAsync(), reason: "Too late");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.invalid_transition");
    }

    // ── Candidates for changing a trip ───────────────────────────────────────────────────────

    [Fact]
    public async Task ChangeCandidates_KeepTheTripsOwnTeamAvailable_AndShowOverlappingTripsAsBooked()
    {
        var mine = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(mine);
        var other = await TeamAsync();
        var (_, otherTrip) = await CreateAssignedAsync(other);
        using var client = Coordinator();

        var body = await GetJsonAsync(client, $"/api/trips/{tripNumber}/candidates");

        var vehicles = body.GetProperty("vehicles").EnumerateArray().ToList();
        var own = vehicles.Single(v => v.GetProperty("vehicleId").GetGuid() == mine.Vehicle.Id);
        var booked = vehicles.Single(v => v.GetProperty("vehicleId").GetGuid() == other.Vehicle.Id);
        Assert.True(own.GetProperty("available").GetBoolean());
        Assert.False(booked.GetProperty("available").GetBoolean());
        Assert.Equal([otherTrip], booked.GetProperty("conflictingTrips").EnumerateArray().Select(t => t.GetString()));

        var ownDriver = body.GetProperty("drivers").EnumerateArray().Single(d => d.GetProperty("userId").GetGuid() == mine.Driver);
        Assert.True(ownDriver.GetProperty("available").GetBoolean());
        var ownMechanic = body.GetProperty("mechanics").EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == mine.Mechanic);
        Assert.Equal(0, ownMechanic.GetProperty("overlappingTrips").GetInt32());
        Assert.Equal("heavy-9", body.GetProperty("requiredVehicleType").GetString());
    }

    [Fact]
    public async Task ChangeCandidates_ForNewTimes_CheckThatWindow()
    {
        var other = await TeamAsync();
        await CreateAssignedAsync(other);
        var (_, tripNumber) = await CreateAssignedAsync(await TeamAsync());
        var start = DateTimeOffset.UtcNow.AddDays(9);
        using var client = Coordinator();

        var body = await GetJsonAsync(client,
            $"/api/trips/{tripNumber}/candidates?plannedStart={Uri.EscapeDataString(start.ToString("O"))}" +
            $"&plannedEnd={Uri.EscapeDataString(start.AddHours(5).ToString("O"))}");

        Assert.Equal(start.ToUnixTimeSeconds(), body.GetProperty("plannedStart").GetDateTimeOffset().ToUnixTimeSeconds());
        var vehicle = body.GetProperty("vehicles").EnumerateArray().Single(v => v.GetProperty("vehicleId").GetGuid() == other.Vehicle.Id);
        Assert.True(vehicle.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task ChangeCandidates_WorkForADraft()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();
        var draft = await ReadJsonAsync(await client.PostAsJsonAsync("/api/trips", new { orderNumber = order.OrderNumber }), HttpStatusCode.Created);

        var body = await GetJsonAsync(client, $"/api/trips/{draft.GetProperty("tripNumber").GetString()}/candidates");

        Assert.Equal(order.OrderNumber, body.GetProperty("orderNumber").GetString());
        Assert.NotEmpty(body.GetProperty("vehicles").EnumerateArray());
    }

    [Fact]
    public async Task ChangeCandidates_AreRefused_AfterTheDriverStarted_ForAnUnknownTrip_AndForHalfAWindow()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver);
        using var client = Coordinator();

        using var started = await client.GetAsync($"/api/trips/{tripNumber}/candidates");
        using var unknown = await client.GetAsync("/api/trips/TRP-0000001/candidates");
        using var half = await client.GetAsync(
            $"/api/trips/{tripNumber}/candidates?plannedStart={Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"))}");

        await AssertProblemAsync(started, HttpStatusCode.Conflict, "trips.invalid_transition");
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "trips.not_found");
        await AssertProblemAsync(half, HttpStatusCode.BadRequest, "validation_failed");
    }

    // ── Cancel ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancelling_ClosesTripAndOrder_KeepsPaid_AndAwaitsTheRefund()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        using var client = Coordinator();

        using var response = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/cancel", new { reason = "Customer closed the site." });

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal("assigned", body.GetProperty("statusWhenCancelled").GetString());
        Assert.True(body.GetProperty("awaitsRefund").GetBoolean());
        Assert.Equal(20160m, body.GetProperty("refundAmount").GetDecimal());
        Assert.Equal(team.Vehicle.Plate, body.GetProperty("vehiclePlate").GetString());
        Assert.Equal(["driver", "mechanic", "customer"],
            body.GetProperty("notified").EnumerateArray().Select(n => n.GetProperty("role").GetString()));

        await using var scope = factory.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking().SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.Cancelled, saved.Status);
        Assert.Equal(OrderPaymentStatus.Paid, saved.PaymentStatus);
        Assert.True(await HasNotificationAsync(team.Driver, $"Trip cancelled · {tripNumber}"));

        using var again = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/cancel", new { reason = "Again" });
        await AssertProblemAsync(again, HttpStatusCode.Conflict, "trips.invalid_transition");
    }

    [Fact]
    public async Task Cancelling_FreesTheDriverForAnotherTrip()
    {
        var team = await TeamAsync();
        var (_, tripNumber) = await CreateAssignedAsync(team);
        using var client = Coordinator();
        (await client.PostAsJsonAsync($"/api/trips/{tripNumber}/cancel", new { reason = "Order withdrawn" })).EnsureSuccessStatusCode();

        var (_, second) = await CreateAssignedAsync(team);

        Assert.StartsWith("TRP-", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_InProgressBeforePickup_IsAllowed_ButNotAfterPickup()
    {
        var before = await TeamAsync();
        var (_, startedTrip) = await CreateAssignedAsync(before);
        await DriveAsync(startedTrip, before.Driver);
        var after = await TeamAsync();
        var (_, pickedUpTrip) = await CreateAssignedAsync(after);
        await DriveAsync(pickedUpTrip, after.Driver, pickUp: true);
        using var client = Coordinator();

        using var allowed = await client.PostAsJsonAsync($"/api/trips/{startedTrip}/cancel", new { reason = "Breakdown" });
        using var refused = await client.PostAsJsonAsync($"/api/trips/{pickedUpTrip}/cancel", new { reason = "Breakdown" });

        var body = await ReadJsonAsync(allowed, HttpStatusCode.OK);
        Assert.Equal("in-progress", body.GetProperty("statusWhenCancelled").GetString());
        await AssertProblemAsync(refused, HttpStatusCode.Conflict, "trips.cargo_picked_up");
    }

    [Fact]
    public async Task Cancelling_NeedsAReason()
    {
        var (_, tripNumber) = await CreateAssignedAsync(await TeamAsync());
        using var client = Coordinator();

        using var response = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/cancel", new { reason = " " });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
    }

    // ── Mark completed (KAN-294) ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task MarkCompleted_AfterTheProofOfDelivery_ClosesTripAndOrder_AndTellsTheDriver()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver, deliver: true, startOrder: order.Id);
        using var client = Coordinator();

        var before = await GetJsonAsync(client, $"/api/trips/{tripNumber}");
        Assert.True(before.GetProperty("canBeMarkedCompleted").GetBoolean());

        using var response = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 50_196, reason = "  Driver's phone died after the delivery  " });

        var body = await ReadJsonAsync(response, HttpStatusCode.OK);
        Assert.Equal("completed", body.GetProperty("status").GetString());
        Assert.Equal(50_196, body.GetProperty("progress").GetProperty("endOdometerKm").GetInt32());
        Assert.False(body.GetProperty("canBeMarkedCompleted").GetBoolean());
        var marked = body.GetProperty("markedCompleted");
        Assert.Equal("Driver's phone died after the delivery", marked.GetProperty("reason").GetString());
        var completed = Assert.Single(body.GetProperty("activity").EnumerateArray(),
            e => e.GetProperty("type").GetString() == "completed");
        Assert.Equal("50196 km", completed.GetProperty("detail").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var savedOrder = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .SingleAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.Completed, savedOrder.Status);
        var vehicle = await scope.ServiceProvider.GetRequiredService<FleetDbContext>().Vehicles.AsNoTracking()
            .SingleAsync(v => v.Id == team.Vehicle.Id);
        Assert.Equal(50_196, vehicle.CurrentOdometerKm);
        Assert.True(await HasNotificationAsync(team.Driver, $"Trip completed · {tripNumber}"));

        // Not a driver update: the dashboard's "driver updates" list only shows what drivers did.
        var attention = await GetJsonAsync(client, "/api/trips/attention");
        Assert.DoesNotContain(attention.GetProperty("driverUpdates").EnumerateArray(),
            u => u.GetProperty("tripNumber").GetString() == tripNumber && u.GetProperty("action").GetString() == "completed");

        using var again = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 50_200, reason = "Again" });
        await AssertProblemAsync(again, HttpStatusCode.Conflict, "trips.invalid_transition");
    }

    [Fact]
    public async Task MarkCompleted_BeforeTheProofOfDelivery_IsRefused()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver, pickUp: true, startOrder: order.Id);
        using var client = Coordinator();

        var details = await GetJsonAsync(client, $"/api/trips/{tripNumber}");
        Assert.False(details.GetProperty("canBeMarkedCompleted").GetBoolean());
        using var response = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 50_196, reason = "Phone died" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "trips.pod_required");
    }

    [Fact]
    public async Task MarkCompleted_ChecksTheOdometerAndTheReason()
    {
        var team = await TeamAsync();
        var (order, tripNumber) = await CreateAssignedAsync(team);
        await DriveAsync(tripNumber, team.Driver, deliver: true, startOrder: order.Id);
        using var client = Coordinator();

        using var notAbove = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 50_100, reason = "Phone died" });
        using var tooFar = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 60_000, reason = "Phone died" });
        using var noReason = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { endOdometerKm = 50_196, reason = " " });
        using var noOdometer = await client.PostAsJsonAsync($"/api/trips/{tripNumber}/mark-completed",
            new { reason = "Phone died" });
        using var unknown = await client.PostAsJsonAsync("/api/trips/TRP-NOPE/mark-completed",
            new { endOdometerKm = 50_196, reason = "Phone died" });

        await AssertProblemAsync(notAbove, HttpStatusCode.BadRequest, "trips.odometer_not_above_start");
        await AssertProblemAsync(tooFar, HttpStatusCode.BadRequest, "trips.odometer_jump_too_large");
        await AssertProblemAsync(noReason, HttpStatusCode.BadRequest, "validation_failed");
        await AssertProblemAsync(noOdometer, HttpStatusCode.BadRequest, "validation_failed");
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "trips.not_found");
        var details = await GetJsonAsync(client, $"/api/trips/{tripNumber}");
        Assert.Equal("in-progress", details.GetProperty("status").GetString());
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

        using var list = await client.GetAsync("/api/trips");
        using var attention = await client.GetAsync("/api/trips/attention");
        using var details = await client.GetAsync("/api/trips/TRP-1");
        using var assign = await client.PutAsJsonAsync("/api/trips/TRP-1/assignment",
            new { vehicleId = Guid.NewGuid(), driverUserId = Guid.NewGuid(), mechanicUserId = Guid.NewGuid() });
        using var cancel = await client.PostAsJsonAsync("/api/trips/TRP-1/cancel", new { reason = "x" });
        using var candidates = await client.GetAsync("/api/trips/TRP-1/candidates");
        using var complete = await client.PostAsJsonAsync("/api/trips/TRP-1/mark-completed", new { endOdometerKm = 1, reason = "x" });

        Assert.All([list, attention, details, assign, cancel, candidates, complete], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private sealed record Team(Vehicle Vehicle, Guid Driver, string DriverName, Guid Mechanic, string MechanicName);

    private async Task<Team> TeamAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var driverName = $"Driver {suffix}";
        var mechanicName = $"Mechanic {suffix}";
        return new Team(
            await AddVehicleAsync(),
            await CreateDriverAsync(factory, name: driverName),
            driverName,
            await CreateMechanicAsync(factory, name: mechanicName),
            mechanicName);
    }

    /// <summary>A paid order and an assigned trip for it, through the API.</summary>
    private async Task<(TransportOrder Order, string TripNumber)> CreateAssignedAsync(
        Team team, DateTimeOffset? start = null, DateTimeOffset? end = null)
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
        var body = await ReadJsonAsync(response, HttpStatusCode.Created);
        return (order, body.GetProperty("tripNumber").GetString()!);
    }

    private static Task<HttpResponseMessage> AssignAsync(
        HttpClient client, string tripNumber, Team team, string? reason = null,
        DateTimeOffset? start = null, DateTimeOffset? end = null) =>
        client.PutAsJsonAsync($"/api/trips/{tripNumber}/assignment", new
        {
            vehicleId = team.Vehicle.Id,
            driverUserId = team.Driver,
            mechanicUserId = team.Mechanic,
            plannedStart = start,
            plannedEnd = end,
            reason,
        });

    /// <summary>The driver's steps, straight through the domain (the driver endpoints come with the driver plan).</summary>
    /// <remarks><paramref name="startOrder"/> also moves that order to in progress, as the real start step does.</remarks>
    private async Task DriveAsync(string tripNumber, Guid driver, bool pickUp = false, bool deliver = false, Guid? startOrder = null)
    {
        if (startOrder is { } orderId)
        {
            await using var ordersScope = factory.Services.CreateAsyncScope();
            var orders = ordersScope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            var order = await orders.Orders.SingleAsync(o => o.Id == orderId);
            order.StartTrip(driver, DateTimeOffset.UtcNow);
            await orders.SaveChangesAsync();
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var trip = await db.Trips.SingleAsync(t => t.TripNumber == tripNumber);
        var now = DateTimeOffset.UtcNow;
        trip.Start(driver, 50_100, now);
        if (pickUp || deliver)
        {
            trip.RecordPickup(driver, "Dilini Perera", PickupCargoCondition.AllLoaded, null, now.AddMinutes(30));
        }

        if (deliver)
        {
            trip.RecordDelivery(driver, now.AddHours(3));
        }

        await db.SaveChangesAsync();
    }

    private async Task<Vehicle> AddVehicleAsync()
    {
        var vehicle = Vehicle.Register(
            $"T{Random.Shared.Next(100, 999)} TM-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Forward", VehicleType.Heavy9t,
            9, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    private async Task<bool> HasNotificationAsync(Guid userId, string title)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications
            .AnyAsync(n => n.RecipientUserId == userId && n.Title == title);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url) =>
        await ReadJsonAsync(await client.GetAsync(url), HttpStatusCode.OK);

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var problem = await ReadJsonAsync(response, status);
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
    }
}
