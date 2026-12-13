using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FleetSync.Application.Drafts;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Infrastructure.Security;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// KAN-309 driver reads against PostgreSQL: today, upcoming, history, this week, one trip and the profile. Drivers only,
/// own trips only (another driver's trip is 404), paging, and sample data only with Drafts:Enabled and only for seeded
/// accounts and sample trips.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DriverTripApiTests(AuthApiFactory factory)
{
    private static readonly DateOnly Today = LocalTime.DayOf(DateTimeOffset.UtcNow);

    // ── Access ────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("/api/trips/driver/today")]
    [InlineData("/api/trips/driver/upcoming")]
    [InlineData("/api/trips/driver/history")]
    [InlineData("/api/trips/driver/stats/week")]
    [InlineData("/api/trips/driver/profile")]
    [InlineData("/api/trips/driver/TRP-1")]
    public async Task Endpoints_NeedASignedInUser(string url)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Mechanic)]
    [InlineData(FleetSyncRoles.Customer)]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.FleetAdministrator)]
    public async Task Endpoints_AreForDriversOnly(string role)
    {
        using var client = ClientFor(factory, role);

        foreach (var url in new[] { "/api/trips/driver/today", "/api/trips/driver/upcoming", "/api/trips/driver/profile" })
        {
            using var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    // ── Today ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Today_ReturnsMyTripWithVehicleAndPeople_AndNoSampleDataOutsideDevelopment()
    {
        var driver = await CreateDriverAsync(factory);
        var mechanic = await CreateMechanicAsync(factory, name: "Ishara Bandara");
        var coordinator = await CreateCoordinatorAsync(factory, name: "Nimal Perera");
        var vehicle = await AddVehicleAsync();
        var trip = await SaveTripAsync(driver, Noon(0), mechanic, coordinator, vehicle.Id);
        using var client = DriverClient(driver);

        var body = await GetJsonAsync(client, "/api/trips/driver/today");

        Assert.Equal(trip.TripNumber, body.GetProperty("tripNumber").GetString());
        Assert.Equal("assigned", body.GetProperty("status").GetString());
        Assert.Equal("not-started", body.GetProperty("stage").GetString());
        Assert.Equal(vehicle.Plate, body.GetProperty("vehicle").GetProperty("plate").GetString());
        Assert.Equal(50_000, body.GetProperty("vehicle").GetProperty("lastOdometerKm").GetInt32());
        Assert.Equal("Nugegoda", body.GetProperty("pickup").GetProperty("city").GetString());

        var people = body.GetProperty("people").EnumerateArray().ToList();
        Assert.Equal(["customer", "mechanic", "coordinator"], people.Select(p => p.GetProperty("role").GetString()));
        Assert.Equal("Ishara Bandara", people[1].GetProperty("name").GetString());
        Assert.Equal("Nimal Perera", people[2].GetProperty("name").GetString());

        // Drafts (DI-40): null outside Development, never made up.
        Assert.Equal(JsonValueKind.Null, people[0].GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("pickup").GetProperty("placeName").ValueKind);
    }

    [Fact]
    public async Task Today_PrefersATripInProgress_AndIs204WhenThereIsNone()
    {
        var driver = await CreateDriverAsync(factory);
        using var client = DriverClient(driver);

        using (var none = await client.GetAsync("/api/trips/driver/today"))
        {
            Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
        }

        await SaveTripAsync(driver, Noon(0));
        var started = await SaveTripAsync(driver, Noon(-1), progress: t => t.Start(driver, 1000, DateTimeOffset.UtcNow));

        var body = await GetJsonAsync(client, "/api/trips/driver/today");

        Assert.Equal(started.TripNumber, body.GetProperty("tripNumber").GetString());
        Assert.Equal("in-progress", body.GetProperty("status").GetString());
        Assert.Equal("started", body.GetProperty("stage").GetString());
    }

    // ── Ownership and 404 ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnotherDriversTrip_IsNotFound_AndNotInMyLists()
    {
        var me = await CreateDriverAsync(factory);
        var other = await CreateDriverAsync(factory);
        var theirs = await SaveTripAsync(other, Noon(2));
        var mine = await SaveTripAsync(me, Noon(2));
        using var client = DriverClient(me);

        using var response = await client.GetAsync($"/api/trips/driver/{theirs.TripNumber}");
        var upcoming = await GetJsonAsync(client, "/api/trips/driver/upcoming");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "trips.not_found");
        Assert.Equal([mine.TripNumber], TripNumbers(upcoming));
        Assert.Equal(mine.TripNumber,
            (await GetJsonAsync(client, $"/api/trips/driver/{mine.TripNumber}")).GetProperty("tripNumber").GetString());
    }

    [Fact]
    public async Task UnknownTrip_Is404()
    {
        using var client = DriverClient(await CreateDriverAsync(factory));

        using var response = await client.GetAsync("/api/trips/driver/TRP-0000000");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "trips.not_found");
    }

    // ── Lists and paging ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Upcoming_IsPaged_SoonestFirst_AndLeavesOutToday()
    {
        var driver = await CreateDriverAsync(factory);
        await SaveTripAsync(driver, Noon(0));
        var third = await SaveTripAsync(driver, Noon(5));
        var first = await SaveTripAsync(driver, Noon(1));
        var second = await SaveTripAsync(driver, Noon(3));
        using var client = DriverClient(driver);

        var page1 = await GetJsonAsync(client, "/api/trips/driver/upcoming?page=1&pageSize=2");
        var page2 = await GetJsonAsync(client, "/api/trips/driver/upcoming?page=2&pageSize=2");
        var defaults = await GetJsonAsync(client, "/api/trips/driver/upcoming");

        Assert.Equal([first.TripNumber, second.TripNumber], TripNumbers(page1));
        Assert.Equal([third.TripNumber], TripNumbers(page2));
        Assert.Equal(3, page1.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page2.GetProperty("page").GetInt32());
        Assert.Equal(20, defaults.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Paging_OutOfRange_Is400(string query)
    {
        using var client = DriverClient(await CreateDriverAsync(factory));

        using var response = await client.GetAsync($"/api/trips/driver/history?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task History_HasCompletedAndCancelled_NewestFirst_AndTheWeekCountsTheCompletedOne()
    {
        var driver = await CreateDriverAsync(factory);
        var now = DateTimeOffset.UtcNow;
        var completed = await SaveTripAsync(driver, now.AddHours(-3), progress: t =>
        {
            t.Start(driver, 1000, now.AddHours(-3));
            t.RecordPickup(driver, "Store keeper", PickupCargoCondition.AllLoaded, null, now.AddHours(-2));
            t.RecordDelivery(driver, now.AddHours(-1));
            t.Complete(driver, 1042, now); // "now" is always inside this week, whenever the test runs
        });
        var cancelled = await SaveTripAsync(driver, now.AddDays(-20),
            progress: t => t.Cancel(Guid.CreateVersion7(), "Customer postponed", now.AddDays(-21)));
        await SaveTripAsync(driver, Noon(2));
        using var client = DriverClient(driver);

        var history = await GetJsonAsync(client, "/api/trips/driver/history");
        var week = await GetJsonAsync(client, "/api/trips/driver/stats/week");

        Assert.Equal([completed.TripNumber, cancelled.TripNumber], TripNumbers(history));
        Assert.Equal("delivered", history.GetProperty("items")[0].GetProperty("stage").GetString());
        Assert.Equal("cancelled", history.GetProperty("items")[1].GetProperty("status").GetString());
        Assert.Equal(1, week.GetProperty("tripCount").GetInt32());
        Assert.Equal(42, week.GetProperty("distanceKm").GetInt32());
    }

    // ── Profile ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Profile_ComesFromTheStaffDirectory_WithDraftFieldsNull_WhenDraftsAreOff()
    {
        var driver = await CreateDriverAsync(factory, name: "Kasun Perera", phone: "0773026618");
        using var client = DriverClient(driver);

        var body = await GetJsonAsync(client, "/api/trips/driver/profile");

        Assert.Equal("Kasun Perera", body.GetProperty("fullName").GetString());
        Assert.Equal("0773026618", body.GetProperty("phone").GetString());
        Assert.Equal("heavy", body.GetProperty("licenceClass").GetString());
        Assert.True(body.GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKind.String, body.GetProperty("licenceExpiry").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("licenceNumber").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("address").ValueKind);
    }

    [Fact]
    public async Task Profile_ForATokenWithNoDriverAccount_Is404()
    {
        using var client = DriverClient(Guid.CreateVersion7());

        using var response = await client.GetAsync("/api/trips/driver/profile");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "trips.driver_profile_not_found");
    }

    // ── Drafts:Enabled ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Profile_WithDraftsOn_ShowsLabelledSamples_OnlyForSeededAccounts()
    {
        var seeded = await CreateDriverAsync(factory);
        await UseSampleAccountEmailAsync(seeded);
        var real = await CreateDriverAsync(factory);
        await using var drafts = DraftsOn();

        var sample = await GetJsonAsync(DriverClient(seeded, drafts), "/api/trips/driver/profile");
        var notSample = await GetJsonAsync(DriverClient(real, drafts), "/api/trips/driver/profile");

        Assert.Equal("SAMPLE-B3318772", sample.GetProperty("licenceNumber").GetString());
        Assert.Equal("Kadawatha (sample)", sample.GetProperty("address").GetString());
        Assert.Equal(JsonValueKind.Null, notSample.GetProperty("licenceNumber").ValueKind);
        Assert.Equal(JsonValueKind.Null, notSample.GetProperty("address").ValueKind);
    }

    [Fact]
    public async Task Profile_ForASeededAccount_HasNoSamples_WhenDraftsAreOff()
    {
        var seeded = await CreateDriverAsync(factory);
        await UseSampleAccountEmailAsync(seeded);

        var body = await GetJsonAsync(DriverClient(seeded), "/api/trips/driver/profile");

        Assert.Equal(JsonValueKind.Null, body.GetProperty("licenceNumber").ValueKind);
    }

    [Fact]
    public async Task Trip_WithDraftsOn_ShowsSampleOrderDetails_OnlyOnSampleTrips()
    {
        var driver = Guid.CreateVersion7();
        var sampleTrip = await SaveTripAsync(driver, Noon(1),
            orderNumber: $"ORD-SAMPLE-{Random.Shared.Next(10_000_000, 99_999_999)}");
        var realTrip = await SaveTripAsync(driver, Noon(2));
        await using var drafts = DraftsOn();
        using var client = DriverClient(driver, drafts);

        var sample = await GetJsonAsync(client, $"/api/trips/driver/{sampleTrip.TripNumber}");
        var real = await GetJsonAsync(client, $"/api/trips/driver/{realTrip.TripNumber}");

        Assert.Equal("SAMPLE pickup warehouse", sample.GetProperty("pickup").GetProperty("placeName").GetString());
        Assert.Equal("SAMPLE delivery store", sample.GetProperty("destination").GetProperty("placeName").GetString());
        Assert.Equal(JsonValueKind.Null, real.GetProperty("pickup").GetProperty("placeName").ValueKind);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private static DateTimeOffset Noon(int daysFromToday) => LocalTime.At(Today.AddDays(daysFromToday), new TimeOnly(12, 0));

    private HttpClient DriverClient(Guid userId, WebApplicationFactory<Program>? host = null)
    {
        var issuer = factory.Services.GetRequiredService<AccessTokenIssuer>();
        var user = new ApplicationUser { Id = userId, Email = "driver@example.com", FullName = "Test Driver" };
        var client = (host ?? factory).CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", issuer.Issue(user, [FleetSyncRoles.Driver]).Token);
        return client;
    }

    /// <summary>Saves an assigned trip for the driver (no order needed: a trip keeps its own copy of the order).</summary>
    private async Task<Trip> SaveTripAsync(
        Guid driver, DateTimeOffset start, Guid? mechanic = null, Guid? coordinator = null, Guid? vehicle = null,
        Action<Trip>? progress = null, string? orderNumber = null)
    {
        var order = new TripOrder(
            Guid.CreateVersion7(), orderNumber ?? $"ORD-T{Random.Shared.Next(10_000_000, 99_999_999)}", "Lanka Tiles",
            new TripStop("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "0772145590"),
            new TripStop("Kurunegala Distribution Yard", "Kurunegala"),
            start, start.AddHours(5), new TripCargo("pallets", "Ceramic tiles", 6200, 12), 96, VehicleType.Heavy9t);
        var coordinatorId = coordinator ?? Guid.CreateVersion7();
        var trip = Trip.Create($"TRP-T{Random.Shared.Next(10_000_000, 99_999_999)}", order, start, start.AddHours(5),
            coordinatorId, null, start.AddDays(-3));
        trip.Assign(vehicle ?? Guid.CreateVersion7(), driver, mechanic ?? Guid.CreateVersion7(), coordinatorId, null,
            start.AddDays(-3));
        progress?.Invoke(trip);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
        return trip;
    }

    /// <summary>The same API with Drafts:Enabled on, as on a hosted demo.</summary>
    private WebApplicationFactory<Program> DraftsOn() =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Drafts:Enabled", "true"));

    /// <summary>Gives the account a seeded-account email (…@fleetsync.local), like the dev test accounts.</summary>
    private async Task UseSampleAccountEmailAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        user!.Email = $"driver-{userId:N}@{DraftsOptions.SampleAccountEmailDomain}";
        Assert.True((await users.UpdateAsync(user)).Succeeded);
    }

    private async Task<Vehicle> AddVehicleAsync()
    {
        var vehicle = Vehicle.Register(
            $"D{Random.Shared.Next(100, 999)} DT-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Elf", VehicleType.Light5t,
            3.5m, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    private static List<string?> TripNumbers(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("tripNumber").GetString()).ToList();

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"Expected {status}, got {response.StatusCode}: {text}");
        Assert.Equal(errorCode, JsonDocument.Parse(text).RootElement.GetProperty("errorCode").GetString());
    }
}
