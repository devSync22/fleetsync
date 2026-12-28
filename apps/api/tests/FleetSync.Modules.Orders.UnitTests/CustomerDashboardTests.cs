using System.Reflection;
using FleetSync.Modules.Orders.Application.CustomerDashboard;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Trips.Contracts;

namespace FleetSync.Modules.Orders.UnitTests;

/// <summary>
/// Customer slice 3: the dashboard's counting and mapping rules. Every time here is fixed, so nothing depends on
/// when the tests run (Sri Lankan midnight and month ends included).
/// </summary>
public sealed class CustomerDashboardTests
{
    // Sri Lanka is UTC+05:30: local 00:00 on 1 Jan 2027 is 18:30 UTC on 31 Dec 2026.
    private static readonly DateTimeOffset JanuaryStartUtc = new(2026, 12, 31, 18, 30, 0, TimeSpan.Zero);

    // ───────────── Completed this month: the Sri Lankan month ─────────────

    [Fact]
    public void MonthBounds_AreTheSriLankanMonth_InUtc()
    {
        var (start, end) = CustomerDashboardRules.MonthBounds(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateTimeOffset(2026, 11, 30, 18, 30, 0, TimeSpan.Zero), start);
        Assert.Equal(JanuaryStartUtc, end);
    }

    [Fact]
    public void MonthBounds_LateOn31DecemberLocal_IsStillDecember()
    {
        // 31 Dec 23:30 in Colombo = 18:00 UTC.
        var (start, end) = CustomerDashboardRules.MonthBounds(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateTimeOffset(2026, 11, 30, 18, 30, 0, TimeSpan.Zero), start);
        Assert.Equal(JanuaryStartUtc, end);
    }

    [Fact]
    public void MonthBounds_JustAfterMidnightOn1JanuaryLocal_IsJanuary_ThoughUtcIsStillDecember()
    {
        // 1 Jan 00:10 in Colombo = 18:40 UTC on 31 Dec.
        var (start, end) = CustomerDashboardRules.MonthBounds(new DateTimeOffset(2026, 12, 31, 18, 40, 0, TimeSpan.Zero));

        Assert.Equal(JanuaryStartUtc, start);
        Assert.Equal(new DateTimeOffset(2027, 1, 31, 18, 30, 0, TimeSpan.Zero), end);
    }

    [Fact]
    public void MonthBounds_StartIsIncluded_EndIsNot()
    {
        var (start, end) = CustomerDashboardRules.MonthBounds(JanuaryStartUtc);

        Assert.Equal(JanuaryStartUtc, start);
        Assert.True(end > JanuaryStartUtc);
        Assert.Equal(JanuaryStartUtc.AddDays(-31), CustomerDashboardRules.MonthBounds(JanuaryStartUtc.AddTicks(-1)).Start);
    }

    // ───────────── KPI counts ─────────────

    [Fact]
    public void OpenStatuses_AreTheWebsOpenStatuses()
    {
        Assert.Equal(
            new[] { OrderStatus.PendingReview, OrderStatus.Quoted, OrderStatus.Accepted, OrderStatus.TripScheduled, OrderStatus.InProgress },
            CustomerDashboardRules.OpenStatuses);
    }

    [Fact]
    public void Kpis_CountOpenOrders_TripsInProgress_AndUnpaidCompleted()
    {
        var byStatus = new Dictionary<OrderStatus, int>
        {
            [OrderStatus.PendingReview] = 2,
            [OrderStatus.Quoted] = 1,
            [OrderStatus.Accepted] = 1,
            [OrderStatus.TripScheduled] = 1,
            [OrderStatus.InProgress] = 3,
            [OrderStatus.Completed] = 5,
            [OrderStatus.Declined] = 4,
            [OrderStatus.QuotationExpired] = 1,
            [OrderStatus.Cancelled] = 2,
        };

        var kpis = CustomerDashboardRules.Kpis(byStatus, quotationsToReview: 1, completedThisMonth: 3, completedThisMonthPaid: 2);

        Assert.Equal(8, kpis.OpenOrders);
        Assert.Equal(1, kpis.QuotationsToReview);
        Assert.Equal(3, kpis.TripsInProgress);
        Assert.Equal(3, kpis.CompletedThisMonth);
        Assert.Equal(1, kpis.CompletedThisMonthUnpaid);
    }

    [Fact]
    public void Kpis_MissingStatuses_CountAsZero()
    {
        var kpis = CustomerDashboardRules.Kpis(
            new Dictionary<OrderStatus, int> { [OrderStatus.Completed] = 2 }, 0, completedThisMonth: 2, completedThisMonthPaid: 2);

        Assert.Equal(new DashboardKpisResponse(0, 0, 0, 2, 0), kpis);
    }

    [Fact]
    public void Empty_HasZeros_NoBannerOrTrip_AndEmptyLists()
    {
        var customer = new DashboardCustomerResponse("Dilini Perera", "Lanka Tiles PLC");

        var empty = CustomerDashboardRules.Empty(customer);

        Assert.Equal(customer, empty.Customer);
        Assert.Equal(new DashboardKpisResponse(0, 0, 0, 0, 0), empty.Kpis);
        Assert.Null(empty.SoonestQuotation);
        Assert.Null(empty.ActiveTrip);
        Assert.Empty(empty.LatestOrders);
        Assert.Empty(empty.RecentPayments);
    }

    // ───────────── Trip card steps ─────────────

    [Fact]
    public void StepTimes_ComeFromTheHistory_AndMissingStepsAreNull()
    {
        var scheduled = new DateTimeOffset(2026, 12, 20, 11, 10, 0, TimeSpan.Zero);
        var started = new DateTimeOffset(2026, 12, 22, 2, 45, 0, TimeSpan.Zero);

        var steps = CustomerDashboardRules.StepTimes(
        [
            (OrderEventType.Submitted, scheduled.AddDays(-2)),
            (OrderEventType.PaymentReceived, scheduled.AddHours(-1)),
            (OrderEventType.TripScheduled, scheduled),
            (OrderEventType.TripStarted, started),
        ]);

        Assert.Equal(new DashboardStepTimes(scheduled, started, null), steps);
    }

    [Fact]
    public void StepTimes_UseTheLatestEntryOfEachKind()
    {
        var first = new DateTimeOffset(2026, 12, 20, 11, 10, 0, TimeSpan.Zero);

        var steps = CustomerDashboardRules.StepTimes(
        [
            (OrderEventType.TripScheduled, first.AddHours(3)),
            (OrderEventType.TripScheduled, first),
            (OrderEventType.Delivered, first.AddDays(1)),
        ]);

        Assert.Equal(first.AddHours(3), steps.AssignedAt);
        Assert.Null(steps.StartedAt);
        Assert.Equal(first.AddDays(1), steps.CompletedAt);
    }

    [Fact]
    public void StepTimes_NoHistory_AllNull() =>
        Assert.Equal(new DashboardStepTimes(null, null, null), CustomerDashboardRules.StepTimes([]));

    // ───────────── Trip card: vehicle, driver and window from ITripsForCustomers ─────────────

    private static readonly DateTimeOffset TripDay = new(2026, 12, 15, 2, 30, 0, TimeSpan.Zero);

    private static readonly DashboardStepTimes Steps = new(TripDay.AddHours(-20), TripDay.AddMinutes(10), null);

    private static readonly CustomerTrip AssignedTrip = new(
        "TRP-2202",
        "in-progress",
        "WP LC-4410",
        "Saman Wijesinghe",
        TripDay,
        TripDay.AddHours(5),
        TripDay.AddMinutes(10),
        TripDay.AddMinutes(40),
        null);

    [Fact]
    public void ActiveTrip_TakesVehicleDriverAndPlannedWindowFromTheTrip_AndStepsFromTheOrder()
    {
        var card = CustomerDashboardRules.ActiveTrip("ORD-1060", "TRP-2202", "Nugegoda", "Kandy", Steps, AssignedTrip);

        Assert.Equal(
            new DashboardTripResponse(
                "ORD-1060", "TRP-2202", "Nugegoda", "Kandy",
                Steps.AssignedAt, Steps.StartedAt, null,
                "WP LC-4410", "Saman Wijesinghe", TripDay, TripDay.AddHours(5)),
            card);
    }

    [Fact]
    public void ActiveTrip_TheTripsOwnNumberWins()
    {
        var card = CustomerDashboardRules.ActiveTrip("ORD-1060", "TRP-2190", "Nugegoda", "Kandy", Steps, AssignedTrip);

        Assert.Equal("TRP-2202", card.TripNumber);
    }

    [Fact]
    public void ActiveTrip_VehicleOrDriverNotFound_StaysNull_ButTheWindowIsShown()
    {
        var unknown = AssignedTrip with { VehiclePlate = null, DriverName = null };

        var card = CustomerDashboardRules.ActiveTrip("ORD-1060", "TRP-2202", "Nugegoda", "Kandy", Steps, unknown);

        Assert.Null(card.VehiclePlate);
        Assert.Null(card.DriverName);
        Assert.Equal((TripDay, TripDay.AddHours(5)), (card.PlannedStart!.Value, card.PlannedEnd!.Value));
    }

    [Fact]
    public void ActiveTrip_WithoutATrip_KeepsTheOrdersTripNumber_AndTheTripFieldsAreNull()
    {
        var card = CustomerDashboardRules.ActiveTrip("ORD-1060", "TRP-2202", "Nugegoda", "Kandy", Steps, trip: null);

        Assert.Equal("TRP-2202", card.TripNumber);
        Assert.Equal(Steps.StartedAt, card.StartedAt);
        Assert.Null(card.VehiclePlate);
        Assert.Null(card.DriverName);
        Assert.Null(card.PlannedStart);
        Assert.Null(card.PlannedEnd);
    }

    // ───────────── Response shape ─────────────

    [Fact]
    public void Response_HasNoCoordinatorOnlyFields()
    {
        var names = Properties(typeof(CustomerDashboardResponse)).Select(p => p.Name).ToList();

        Assert.DoesNotContain("ViewCount", names);
        Assert.DoesNotContain("ReviewedByUserId", names);
        Assert.DoesNotContain("CustomerUserId", names);
        Assert.DoesNotContain("Draft", names);
        Assert.Contains("InvoiceId", names);
        Assert.Contains("VehiclePlate", names);
    }

    /// <summary>The properties of a response record and of every record inside it (lists included).</summary>
    private static IEnumerable<PropertyInfo> Properties(Type type)
    {
        foreach (var property in type.GetProperties())
        {
            yield return property;
            var inner = property.PropertyType.IsGenericType
                ? property.PropertyType.GetGenericArguments()[0]
                : Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (inner.Namespace == typeof(CustomerDashboardResponse).Namespace)
            {
                foreach (var nested in Properties(inner))
                {
                    yield return nested;
                }
            }
        }
    }
}
