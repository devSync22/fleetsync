using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Trips;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Reports;

/// <summary>
/// Reports & Data Export (reports-plan.md) against PostgreSQL: reports built from real trips and orders, filters,
/// validation, exported files and coordinator-only access. Each test filters by its own new customer, so data other
/// tests leave in the shared database doesn't change the numbers.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReportsApiTests(AuthApiFactory factory)
{
    private static readonly TimeZoneInfo Colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    private static string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Colombo).DateTime).ToString("yyyy-MM-dd");

    private HttpClient Coordinator() => ClientFor(factory, FleetSyncRoles.Coordinator);

    // ── Reports ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TripSummary_ForACustomer_CountsTheirCompletedTrip_WithOdometerDistance_AndPaidFare()
    {
        var (order, _) = await CompletedTripAsync(startKm: 50_100, endKm: 50_300);
        using var client = Coordinator();

        var report = await GetJsonAsync(client, $"/api/reports/trip-summary?from={Today}&to={Today}&customerId={order.CustomerUserId}");

        Assert.Equal("trip-summary", report.GetProperty("type").GetString());
        Assert.Equal("Trip summary", report.GetProperty("title").GetString());
        Assert.EndsWith(order.Customer.CompanyName, report.GetProperty("scope").GetString(), StringComparison.Ordinal);
        Assert.Equal("1", Stat(report, "Trips completed"));
        Assert.Equal("0", Stat(report, "Trips cancelled"));
        Assert.Equal("200 km", Stat(report, "Distance driven"));
        // The test order's quotation is LKR 20,160 and paid.
        Assert.Equal("LKR 20K", Stat(report, "Revenue"));

        var heavy = Row(report, "Heavy · 9 t");
        Assert.Equal(["Heavy · 9 t", "1", "200 km", "20,160", "0"], heavy);
        var bar = Assert.Single(report.GetProperty("chart").GetProperty("bars").EnumerateArray());
        Assert.Equal(1m, bar.GetProperty("value").GetDecimal());
    }

    [Fact]
    public async Task DriverActivity_ListsTheDriver_ByName()
    {
        var (order, driverName) = await CompletedTripAsync(startKm: 10_000, endKm: 10_150);
        using var client = Coordinator();

        var report = await GetJsonAsync(client, $"/api/reports/driver-activity?from={Today}&to={Today}&customerId={order.CustomerUserId}");

        Assert.Equal([driverName, "1", "150 km", "0", "0"], Row(report, driverName));
        Assert.Equal("1", Stat(report, "Active drivers"));
    }

    [Fact]
    public async Task OrdersPayments_ForACustomer_CountsTheirPaidOrder_AndIgnoresTheBase()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();

        var report = await GetJsonAsync(
            client, $"/api/reports/orders-payments?from={Today}&to={Today}&customerId={order.CustomerUserId}&base=Kandy%20depot");

        Assert.Equal("1", Stat(report, "Orders received"));
        Assert.Equal("1", Stat(report, "Quotations sent"));
        Assert.Equal("1", Stat(report, "Accepted"));
        Assert.Equal(["Paid", "1", "20,160", "100%"], Row(report, "Paid"));
        Assert.Equal("Orders have no base, so the base filter doesn't apply.", report.GetProperty("scopeNote").GetString());
    }

    [Fact]
    public async Task VehicleUtilisation_ForABaseWithNoVehicles_IsEmpty_AndIgnoresTheCustomer()
    {
        using var client = Coordinator();

        var report = await GetJsonAsync(
            client, $"/api/reports/vehicle-utilisation?from={Today}&to={Today}&base=Nowhere&customerId={Guid.NewGuid()}");

        Assert.Equal("0", Stat(report, "Days on trips"));
        Assert.Equal("Nowhere, Unknown customer", report.GetProperty("scope").GetString());
        Assert.Contains("customer filter doesn't apply", report.GetProperty("scopeNote").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Options_ListTheCustomersWhoOrdered()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        using var client = Coordinator();

        var options = await GetJsonAsync(client, "/api/reports/options");

        Assert.Contains(options.GetProperty("customers").EnumerateArray(), c =>
            c.GetProperty("id").GetGuid() == order.CustomerUserId
            && c.GetProperty("name").GetString() == order.Customer.CompanyName);
        Assert.Equal(JsonValueKind.Array, options.GetProperty("bases").ValueKind);
    }

    [Fact]
    public async Task Reports_RefuseAnUnknownType_AndABadPeriod()
    {
        using var client = Coordinator();

        using var unknown = await client.GetAsync($"/api/reports/fuel-usage?from={Today}&to={Today}");
        using var missing = await client.GetAsync("/api/reports/trip-summary");
        using var backwards = await client.GetAsync("/api/reports/trip-summary?from=2026-12-10&to=2026-12-01");
        using var tooLong = await client.GetAsync("/api/reports/trip-summary?from=2025-01-01&to=2026-12-31");

        await AuthTestHelpers.AssertProblemAsync(unknown, HttpStatusCode.NotFound, "reports.unknown_type");
        var problem = await AuthTestHelpers.AssertProblemAsync(missing, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("from", out _));
        await AuthTestHelpers.AssertProblemAsync(backwards, HttpStatusCode.BadRequest, "validation_failed");
        await AuthTestHelpers.AssertProblemAsync(tooLong, HttpStatusCode.BadRequest, "validation_failed");
    }

    // ── Exports ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ExportPdf_KeepsTheFile_ListsIt_AndDownloadsIt()
    {
        var (order, _) = await CompletedTripAsync(startKm: 70_000, endKm: 70_080);
        using var client = Coordinator();

        using var created = await client.PostAsJsonAsync("/api/reports/exports", new
        {
            type = "trip-summary", from = Today, to = Today, customerId = order.CustomerUserId, format = "pdf",
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var export = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
        var id = export.GetProperty("id").GetGuid();
        Assert.Equal("pdf", export.GetProperty("format").GetString());
        Assert.StartsWith("Trip summary · ", export.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal($"trip-summary_{Today}_{Today}.pdf", export.GetProperty("fileName").GetString());
        Assert.Equal($"/api/reports/exports/{id}/file", created.Headers.Location?.ToString());

        var list = await GetJsonAsync(client, "/api/reports/exports?limit=50");
        Assert.Contains(list.EnumerateArray(), e => e.GetProperty("id").GetGuid() == id);

        using var file = await client.GetAsync($"/api/reports/exports/{id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("application/pdf", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"trip-summary_{Today}_{Today}.pdf", file.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("%PDF"u8.ToArray(), (await file.Content.ReadAsByteArrayAsync())[..4]);
    }

    [Fact]
    public async Task ExportExcel_IsAnXlsxFile()
    {
        using var client = Coordinator();

        using var created = await client.PostAsJsonAsync("/api/reports/exports", new
        {
            type = "orders-payments", from = Today, to = Today, customerId = Guid.NewGuid(), format = "excel",
        });
        var export = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
        using var file = await client.GetAsync($"/api/reports/exports/{export.GetProperty("id").GetGuid()}/file");

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("excel", export.GetProperty("format").GetString());
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.Content.Headers.ContentType?.MediaType);
        // An .xlsx file is a zip archive.
        Assert.Equal("PK"u8.ToArray(), (await file.Content.ReadAsByteArrayAsync())[..2]);
    }

    [Fact]
    public async Task Exports_RefuseABadRequest_AndAnUnknownFile()
    {
        using var client = Coordinator();

        using var badFormat = await client.PostAsJsonAsync("/api/reports/exports", new { type = "trip-summary", from = Today, to = Today, format = "csv" });
        using var badType = await client.PostAsJsonAsync("/api/reports/exports", new { type = "fuel", from = Today, to = Today, format = "pdf" });
        using var badLimit = await client.GetAsync("/api/reports/exports?limit=500");
        using var unknown = await client.GetAsync($"/api/reports/exports/{Guid.NewGuid()}/file");

        var format = await AuthTestHelpers.AssertProblemAsync(badFormat, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(format.GetProperty("errors").TryGetProperty("format", out _));
        var type = await AuthTestHelpers.AssertProblemAsync(badType, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(type.GetProperty("errors").TryGetProperty("type", out _));
        await AuthTestHelpers.AssertProblemAsync(badLimit, HttpStatusCode.BadRequest, "validation_failed");
        await AuthTestHelpers.AssertProblemAsync(unknown, HttpStatusCode.NotFound, "reports.export_not_found");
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

        using var options = await client.GetAsync("/api/reports/options");
        using var report = await client.GetAsync($"/api/reports/trip-summary?from={Today}&to={Today}");
        using var list = await client.GetAsync("/api/reports/exports");
        using var create = await client.PostAsJsonAsync("/api/reports/exports", new { type = "trip-summary", from = Today, to = Today, format = "pdf" });
        using var file = await client.GetAsync($"/api/reports/exports/{Guid.NewGuid()}/file");

        Assert.All([options, report, list, create, file], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task Reports_NeedASignedInUser()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/reports/options");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    /// <summary>A paid order with a trip its new driver started and completed a few minutes ago.</summary>
    private async Task<(TransportOrder Order, string DriverName)> CompletedTripAsync(int startKm, int endKm)
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var driverName = $"Driver {Guid.NewGuid():N}"[..13];
        var driver = await CreateDriverAsync(factory, name: driverName);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var trip = TripsTestHelpers.NewTrip(order).Assigned(driver);
        var now = DateTimeOffset.UtcNow.AddMinutes(-20);
        trip.Start(driver, startKm, now);
        trip.RecordPickup(driver, "Dilini Perera", PickupCargoCondition.AllLoaded, null, now.AddMinutes(1));
        trip.RecordDelivery(driver, now.AddMinutes(2));
        trip.Complete(driver, endKm, now.AddMinutes(3));
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
        return (order, driverName);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string? Stat(JsonElement report, string label) =>
        report.GetProperty("stats").EnumerateArray().Single(s => s.GetProperty("label").GetString() == label)
            .GetProperty("value").GetString();

    private static string[] Row(JsonElement report, string first) =>
        report.GetProperty("table").GetProperty("rows").EnumerateArray()
            .Select(r => r.GetProperty("cells").EnumerateArray().Select(c => c.GetProperty("text").GetString() ?? string.Empty).ToArray())
            .Single(cells => cells[0] == first);
}
