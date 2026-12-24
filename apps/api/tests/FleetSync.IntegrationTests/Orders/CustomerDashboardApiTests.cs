using System.Net;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Trips;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Application.CustomerDashboard;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;

namespace FleetSync.IntegrationTests.Orders;

/// <summary>
/// The customer's Dashboard (customer slice 3) against PostgreSQL: counts per status, the banner and lists, the trip
/// card, company scoping and who may call it. Every test uses customers in a company of their own.
/// <para>
/// No test depends on the real time near a Sri Lankan midnight or month end: orders are built at fixed past times,
/// and "completed this month" is checked through the service with a fixed clock. Only the quotations that must still
/// be valid for the HTTP tests are placed relative to now, and their counts don't depend on the calendar month.
/// </para>
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CustomerDashboardApiTests(AuthApiFactory factory)
{
    private const string Dashboard = "/api/customer/dashboard";

    /// <summary>A fixed past day, far from any month end, for orders whose times don't matter.</summary>
    private static readonly DateTimeOffset March2025 = new(2025, 3, 10, 4, 0, 0, TimeSpan.Zero);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    /// <summary>A timestamp property as a point in time, so "…21.1877950" and "…21.187795" compare equal.</summary>
    private static DateTimeOffset TimeOf(JsonElement element, string property) =>
        element.GetProperty(property).GetDateTimeOffset();

    private static int Kpi(JsonElement body, string name) => body.GetProperty("kpis").GetProperty(name).GetInt32();

    // ───────────── Empty ─────────────

    [Fact]
    public async Task NewCompany_GetsZeros_NoBannerOrTrip_AndEmptyLists()
    {
        var customer = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, customer).GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(customer.FullName, body.GetProperty("customer").GetProperty("fullName").GetString());
        Assert.Equal(customer.CompanyName, body.GetProperty("customer").GetProperty("companyName").GetString());
        foreach (var kpi in new[] { "openOrders", "quotationsToReview", "tripsInProgress", "completedThisMonth", "completedThisMonthUnpaid" })
        {
            Assert.Equal(0, Kpi(body, kpi));
        }

        Assert.Equal(JsonValueKind.Null, body.GetProperty("soonestQuotation").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("activeTrip").ValueKind);
        Assert.Equal(0, body.GetProperty("latestOrders").GetArrayLength());
        Assert.Equal(0, body.GetProperty("recentPayments").GetArrayLength());
    }

    // ───────────── Counts ─────────────

    [Fact]
    public async Task Counts_FollowEachStatus_AndAPastDueQuotationIsNotToReview()
    {
        var customer = await CreateCustomerAsync(factory);
        var now = DateTimeOffset.UtcNow;

        // Open: pending, quoted (valid), quoted (past due, not yet expired by the job), accepted, trip scheduled, in progress.
        await SaveAsync(customer, Stage.Pending, March2025);
        await SaveAsync(customer, Stage.Quoted, now.AddHours(-1), validUntil: now.AddDays(1));
        await SaveAsync(customer, Stage.Quoted, now.AddDays(-2), validUntil: now.AddMinutes(-5));
        await SaveAsync(customer, Stage.Accepted, March2025);
        await SaveAsync(customer, Stage.TripScheduled, March2025);
        await SaveAsync(customer, Stage.InProgress, March2025);
        // Closed: completed (in March 2025, so never "this month"), declined, expired, cancelled.
        await SaveAsync(customer, Stage.Completed, March2025);
        await SaveAsync(customer, Stage.Declined, March2025);
        await SaveAsync(customer, Stage.Expired, March2025);
        await SaveAsync(customer, Stage.Cancelled, March2025);

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        Assert.Equal(6, Kpi(body, "openOrders"));
        Assert.Equal(1, Kpi(body, "quotationsToReview"));
        Assert.Equal(1, Kpi(body, "tripsInProgress"));
        Assert.Equal(0, Kpi(body, "completedThisMonth"));
        Assert.Equal(0, Kpi(body, "completedThisMonthUnpaid"));
    }

    [Fact]
    public async Task CompletedThisMonth_CountsTheSriLankanMonth_WithAFixedClock()
    {
        var customer = await CreateCustomerAsync(factory);

        // Closed 15 Dec 2025, 31 Dec 23:30 Colombo (18:00 UTC) and 1 Jan 2026 00:10 Colombo (18:40 UTC on 31 Dec).
        await SaveAsync(customer, Stage.Completed, new DateTimeOffset(2025, 12, 10, 4, 0, 0, TimeSpan.Zero),
            closedAt: new DateTimeOffset(2025, 12, 15, 6, 0, 0, TimeSpan.Zero));
        await SaveAsync(customer, Stage.Completed, new DateTimeOffset(2025, 12, 20, 4, 0, 0, TimeSpan.Zero),
            closedAt: new DateTimeOffset(2025, 12, 31, 18, 0, 0, TimeSpan.Zero));
        await SaveAsync(customer, Stage.Completed, new DateTimeOffset(2025, 12, 21, 4, 0, 0, TimeSpan.Zero),
            closedAt: new DateTimeOffset(2025, 12, 31, 18, 40, 0, TimeSpan.Zero));

        // 31 Dec 23:50 in Colombo: December holds two of them.
        var december = await GetWithClockAsync(customer, new DateTimeOffset(2025, 12, 31, 18, 20, 0, TimeSpan.Zero));
        // 1 Jan 00:20 in Colombo, although UTC is still 31 December: January holds one.
        var january = await GetWithClockAsync(customer, new DateTimeOffset(2025, 12, 31, 18, 50, 0, TimeSpan.Zero));

        Assert.Equal(2, december.Kpis.CompletedThisMonth);
        Assert.Equal(1, january.Kpis.CompletedThisMonth);
        // A completed order was paid before its trip was scheduled, so none is unpaid.
        Assert.Equal(0, december.Kpis.CompletedThisMonthUnpaid);
        Assert.Equal(0, january.Kpis.CompletedThisMonthUnpaid);
    }

    // ───────────── Banner and lists ─────────────

    [Fact]
    public async Task Banner_IsTheAwaitingQuotationThatExpiresSoonest()
    {
        var customer = await CreateCustomerAsync(factory);
        var now = StoredTime.Truncate(DateTimeOffset.UtcNow);
        var soonestValidity = now.AddHours(5);
        await SaveAsync(customer, Stage.Quoted, now.AddHours(-1), validUntil: now.AddDays(2), destinationCity: "Matara");
        var soonest = await SaveAsync(customer, Stage.Quoted, now.AddHours(-1), validUntil: soonestValidity, destinationCity: "Kandy");
        await SaveAsync(customer, Stage.Quoted, now.AddDays(-2), validUntil: now.AddMinutes(-5), destinationCity: "Galle");

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        var banner = body.GetProperty("soonestQuotation");
        Assert.Equal(soonest, banner.GetProperty("orderNumber").GetString());
        Assert.Equal("Nugegoda", banner.GetProperty("pickupCity").GetString());
        Assert.Equal("Kandy", banner.GetProperty("destinationCity").GetString());
        Assert.Equal(27660m, banner.GetProperty("total").GetDecimal());
        Assert.Equal(soonestValidity, TimeOf(banner, "validUntil"));
        Assert.Equal(2, Kpi(body, "quotationsToReview"));
    }

    [Fact]
    public async Task LatestOrders_AreTheNewestFour_NewestFirst()
    {
        var customer = await CreateCustomerAsync(factory);
        var numbers = new List<string>();
        for (var day = 0; day < 5; day++)
        {
            numbers.Add(await SaveAsync(customer, Stage.Pending, March2025.AddDays(day)));
        }

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        var rows = body.GetProperty("latestOrders").EnumerateArray().ToList();
        Assert.Equal(new string?[] { numbers[4], numbers[3], numbers[2], numbers[1] }, rows.Select(r => r.GetProperty("orderNumber").GetString()));
        var first = rows[0];
        Assert.Equal(March2025.AddDays(4), TimeOf(first, "createdAt"));
        Assert.Equal("Ceramic tiles", first.GetProperty("cargoType").GetString());
        Assert.Equal(6200m, first.GetProperty("weightKg").GetDecimal());
        Assert.Equal("pending-review", first.GetProperty("status").GetString());
    }

    [Fact]
    public async Task RecentPayments_AreTheNewestTwoReceived_FromTheHistory()
    {
        var customer = await CreateCustomerAsync(factory);
        await SaveAsync(customer, Stage.Paid, March2025);
        var middle = await SaveAsync(customer, Stage.Paid, March2025.AddDays(1));
        var newest = await SaveAsync(customer, Stage.TripScheduled, March2025.AddDays(2));
        await SaveAsync(customer, Stage.Accepted, March2025.AddDays(3)); // accepted, not paid

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        var rows = body.GetProperty("recentPayments").EnumerateArray().ToList();
        Assert.Equal(new string?[] { newest, middle }, rows.Select(r => r.GetProperty("orderNumber").GetString()));
        // Paid three minutes after the order was placed (SaveAsync's timeline).
        Assert.Equal(March2025.AddDays(2).AddMinutes(3), TimeOf(rows[0], "paidAt"));
        Assert.Equal(27660m, rows[0].GetProperty("amount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("invoiceId").ValueKind);
    }

    [Fact]
    public async Task ActiveTrip_IsTheLatestStarted_WithStepTimesFromTheHistory_AndNoTripDetailsWithoutATrip()
    {
        var customer = await CreateCustomerAsync(factory);
        await SaveAsync(customer, Stage.InProgress, March2025);
        var latest = await SaveAsync(customer, Stage.InProgress, March2025.AddDays(1), destinationCity: "Kandy");
        await SaveAsync(customer, Stage.TripScheduled, March2025.AddDays(2));

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        var trip = body.GetProperty("activeTrip");
        Assert.Equal(latest, trip.GetProperty("orderNumber").GetString());
        Assert.StartsWith("TRP-T", trip.GetProperty("tripNumber").GetString());
        Assert.Equal("Kandy", trip.GetProperty("destinationCity").GetString());
        Assert.Equal(March2025.AddDays(1).AddMinutes(4), TimeOf(trip, "assignedAt"));
        Assert.Equal(March2025.AddDays(1).AddMinutes(5), TimeOf(trip, "startedAt"));
        Assert.Equal(JsonValueKind.Null, trip.GetProperty("completedAt").ValueKind);
        // These orders have no row in the Trips module, so ITripsForCustomers finds nothing.
        foreach (var field in new[] { "vehiclePlate", "driverName", "plannedStart", "plannedEnd" })
        {
            Assert.Equal(JsonValueKind.Null, trip.GetProperty(field).ValueKind);
        }

        Assert.Equal(2, Kpi(body, "tripsInProgress"));
    }

    [Fact]
    public async Task ActiveTrip_HasTheVehicleDriverAndPlannedWindow_FromTheTrip()
    {
        var customer = await CreateCustomerAsync(factory);
        var orderNumber = await SaveAsync(customer, Stage.InProgress, March2025);

        // A real assigned trip for that order: a vehicle in Fleet, a driver account in Auth.
        var plate = $"T{Random.Shared.Next(100, 999)} CD-{Random.Shared.Next(1000, 9999)}";
        var vehicle = Vehicle.Register(plate, "Isuzu", "Forward", VehicleType.Heavy9t, 9, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        var driverName = $"Saman Driver {Guid.NewGuid().ToString("N")[..6]}";
        var driverId = await CreateDriverAsync(factory, name: driverName);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var fleet = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
            fleet.Vehicles.Add(vehicle);
            await fleet.SaveChangesAsync();
        }

        TransportOrder order;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            order = await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders
                .AsNoTracking()
                .SingleAsync(o => o.OrderNumber == orderNumber);
        }

        var trip = TripsTestHelpers.NewTrip(order);
        trip.Assign(vehicle.Id, driverId, Guid.CreateVersion7(), TripsTestHelpers.Coordinator, null, DateTimeOffset.UtcNow);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var tripsDb = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            tripsDb.Trips.Add(trip);
            await tripsDb.SaveChangesAsync();
        }

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Dashboard));

        var card = body.GetProperty("activeTrip");
        Assert.Equal(orderNumber, card.GetProperty("orderNumber").GetString());
        Assert.Equal(trip.TripNumber, card.GetProperty("tripNumber").GetString());
        Assert.Equal(plate, card.GetProperty("vehiclePlate").GetString());
        Assert.Equal(driverName, card.GetProperty("driverName").GetString());
        Assert.Equal(trip.PlannedStart, TimeOf(card, "plannedStart"), TimeSpan.FromMilliseconds(1));
        Assert.Equal(trip.PlannedEnd, TimeOf(card, "plannedEnd"), TimeSpan.FromMilliseconds(1));
        // Step times still come from the order's history.
        Assert.Equal(March2025.AddMinutes(5), TimeOf(card, "startedAt"));
    }

    // ───────────── Company scoping ─────────────

    [Fact]
    public async Task AnotherCompanysOrders_QuotationsTripsAndPayments_AreNotShown()
    {
        var mine = await CreateCustomerAsync(factory);
        var other = await CreateCustomerAsync(factory);
        var now = DateTimeOffset.UtcNow;
        await SaveAsync(other, Stage.Pending, March2025);
        await SaveAsync(other, Stage.Quoted, now.AddHours(-1), validUntil: now.AddDays(1));
        await SaveAsync(other, Stage.InProgress, March2025);
        await SaveAsync(other, Stage.Completed, March2025);
        var myOrder = await SaveAsync(mine, Stage.Pending, March2025);

        var body = await JsonAsync(await ClientFor(factory, mine).GetAsync(Dashboard));

        Assert.Equal(1, Kpi(body, "openOrders"));
        Assert.Equal(0, Kpi(body, "quotationsToReview"));
        Assert.Equal(0, Kpi(body, "tripsInProgress"));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("soonestQuotation").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("activeTrip").ValueKind);
        Assert.Equal(0, body.GetProperty("recentPayments").GetArrayLength());
        Assert.Equal(myOrder, Assert.Single(body.GetProperty("latestOrders").EnumerateArray()).GetProperty("orderNumber").GetString());
    }

    [Fact]
    public async Task ColleagueInTheSameCompany_SeesTheCompanysOrders()
    {
        var placedBy = await CreateCustomerAsync(factory);
        var colleague = await CreateCustomerAsync(factory, sameCompanyAs: placedBy);
        await SaveAsync(placedBy, Stage.InProgress, March2025);

        var body = await JsonAsync(await ClientFor(factory, colleague).GetAsync(Dashboard));

        Assert.Equal(1, Kpi(body, "tripsInProgress"));
        Assert.Equal(JsonValueKind.Object, body.GetProperty("activeTrip").ValueKind);
        Assert.Equal(colleague.FullName, body.GetProperty("customer").GetProperty("fullName").GetString());
    }

    // ───────────── Who may call it ─────────────

    [Fact]
    public async Task WithoutAToken_Is401()
    {
        var response = await factory.CreateClient().GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Coordinator_Is403()
    {
        var response = await OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator).GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CustomerWithoutACompany_Is403ProfileMissing()
    {
        var customer = await CreateCustomerAsync(factory, withCompany: false);

        var response = await ClientFor(factory, customer).GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    // ───────────── Helpers ─────────────

    /// <summary>How far <see cref="SaveAsync"/> takes an order.</summary>
    private enum Stage
    {
        Pending,
        Quoted,
        Accepted,
        Paid,
        TripScheduled,
        InProgress,
        Completed,
        Declined,
        Expired,
        Cancelled,
    }

    /// <summary>
    /// Saves an order for the customer's company, moved through the domain to <paramref name="stage"/> on a fixed
    /// timeline: placed at <paramref name="placed"/>, quoted +1 min, accepted (or declined) +2, paid (or cancelled)
    /// +3, trip scheduled +4, started +5, completed +6 (or at <paramref name="closedAt"/>). The quotation is valid
    /// until <paramref name="validUntil"/> (default: a day after placing).
    /// </summary>
    private async Task<string> SaveAsync(
        TestCustomer customer,
        Stage stage,
        DateTimeOffset placed,
        DateTimeOffset? validUntil = null,
        DateTimeOffset? closedAt = null,
        string destinationCity = "Kurunegala")
    {
        var number = $"ORD-T{Random.Shared.Next(10_000_000, 99_999_999)}";
        var order = TransportOrder.Submit(
            number,
            customer.UserId,
            customer.CompanyId,
            new CustomerSnapshot(customer.CompanyName, customer.FullName, customer.Phone, customer.Email),
            new Location("No. 215, Nawala Road", "Nugegoda"),
            new Location("Distribution Yard", destinationCity),
            placed.AddDays(2),
            null,
            new CargoDetails(CargoType.Pallets, "Ceramic tiles", 6200, 12, Name: "Ceramic tiles"),
            null,
            placed);

        if (stage != Stage.Pending)
        {
            var validity = validUntil ?? placed.AddDays(1);
            order.SendQuotation(
                $"QT-T{Random.Shared.Next(10_000_000, 99_999_999)}",
                VehicleType.Heavy9t,
                96,
                [
                    new QuotationLine(QuotationLineKind.Distance, "Distance charge", "96 km × LKR 210", 20160, 0),
                    new QuotationLine(QuotationLineKind.Load, "Load charge", "6.2 t", 7500, 1),
                ],
                validity,
                null,
                Guid.CreateVersion7(),
                placed.AddMinutes(1));

            switch (stage)
            {
                case Stage.Declined:
                    order.DeclineQuotation("Too expensive", placed.AddMinutes(2));
                    break;
                case Stage.Expired:
                    order.ExpireQuotation(validity.AddMinutes(1));
                    break;
                case Stage.Quoted:
                    break;
                default:
                    order.AcceptQuotation(placed.AddMinutes(2));
                    break;
            }
        }

        if (stage == Stage.Cancelled)
        {
            order.Cancel("Plans changed", null, placed.AddMinutes(3));
        }

        if (stage is Stage.Paid or Stage.TripScheduled or Stage.InProgress or Stage.Completed)
        {
            order.RecordPayment(true, "PAY-TEST", placed.AddMinutes(3));
        }

        if (stage is Stage.TripScheduled or Stage.InProgress or Stage.Completed)
        {
            order.ScheduleTrip(Guid.CreateVersion7(), $"TRP-T{Random.Shared.Next(1_000_000, 9_999_999)}", Guid.CreateVersion7(), placed.AddMinutes(4));
        }

        if (stage is Stage.InProgress or Stage.Completed)
        {
            order.StartTrip(null, placed.AddMinutes(5));
        }

        if (stage == Stage.Completed)
        {
            order.Complete(null, closedAt ?? placed.AddMinutes(6));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return number;
    }

    /// <summary>The dashboard as the service builds it at a fixed time, against the real database.</summary>
    private async Task<CustomerDashboardResponse> GetWithClockAsync(TestCustomer customer, DateTimeOffset now)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = new CustomerDashboardService(
            scope.ServiceProvider.GetRequiredService<OrdersDbContext>(),
            scope.ServiceProvider.GetRequiredService<ITripsForCustomers>(),
            scope.ServiceProvider.GetRequiredService<Modules.Payments.Contracts.IInvoiceLookup>(),
            new FixedClock(now));
        var context = new CustomerContext(
            customer.UserId,
            customer.CompanyId!.Value,
            new CustomerSnapshot(customer.CompanyName, customer.FullName, customer.Phone, customer.Email));
        return await service.GetAsync(context, CancellationToken.None);
    }

    /// <summary>A clock that always says <paramref name="now"/>.</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
