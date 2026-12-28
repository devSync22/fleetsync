using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Reports.Application;
using FleetSync.Modules.Trips.Contracts;

namespace FleetSync.Modules.Reports.UnitTests;

public sealed class ReportBuilderTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-17T06:00:00Z");
    private static readonly ReportPeriod December = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), Today);

    private static readonly VehicleInfo Light = Vehicle("WP LH-2045", VehicleType.Light5t, "Colombo depot");
    private static readonly VehicleInfo Heavy = Vehicle("CP LF-2210", VehicleType.Heavy14t, "Kandy depot");
    private static readonly VehicleInfo InGarage = Vehicle("NW LE-7730", VehicleType.Heavy9t, "Colombo depot", VehicleStatus.UnderMaintenance);

    private static readonly Guid Kasun = Guid.NewGuid();
    private static readonly Guid Ruwan = Guid.NewGuid();

    /// <summary>A Colombo wall-clock time (UTC+05:30).</summary>
    private static DateTimeOffset Colombo(string day, string time) => DateTimeOffset.Parse($"{day}T{time}:00+05:30");

    private static VehicleInfo Vehicle(string plate, VehicleType type, string homeBase, VehicleStatus status = VehicleStatus.Available) =>
        new(Guid.NewGuid(), plate, "Isuzu", "Elf", type, type == VehicleType.Light5t ? 5 : 14, homeBase, status, 100_000);

    private static ReportTrip Trip(
        VehicleInfo vehicle, Guid driver, string status, DateTimeOffset plannedStart,
        DateTimeOffset? started = null, DateTimeOffset? completed = null, DateTimeOffset? cancelled = null,
        int? startKm = null, int? endKm = null, Guid? orderId = null) =>
        new(Guid.NewGuid(), "TRP-2300", orderId ?? Guid.NewGuid(), "Kandy Builders", status, "light-5", vehicle.Id, driver,
            plannedStart, plannedStart.AddHours(5), started, completed, cancelled, startKm, endKm);

    private static ReportInputs Inputs(
        IReadOnlyList<ReportTrip>? trips = null,
        IReadOnlyList<ReportOrderAmount>? amounts = null,
        IReadOnlyList<ReportOrder>? orders = null,
        ReportPeriod? period = null) =>
        new(
            period ?? December,
            Now,
            trips ?? [],
            new[] { Light, Heavy, InGarage }.ToDictionary(v => v.Id),
            [Light, Heavy, InGarage],
            (amounts ?? []).ToDictionary(a => a.OrderId),
            orders ?? [],
            [new StaffDriverRef(Kasun, "Kasun Jayasinghe"), new StaffDriverRef(Ruwan, "Ruwan Silva"), new StaffDriverRef(Guid.NewGuid(), "Asanka Perera")],
            new Dictionary<Guid, string> { [Kasun] = "Kasun Jayasinghe", [Ruwan] = "Ruwan Silva" });

    private static string Stat(ReportBody body, string label) => body.Stats.Single(s => s.Label == label).Value;

    private static string[] Row(ReportBody body, string first) =>
        body.Table.Rows.Single(r => r.Cells[0].Text == first).Cells.Select(c => c.Text).ToArray();

    // ---- Trip summary --------------------------------------------------------------------------------------------

    [Fact]
    public void TripSummary_CountsCompletedAndCancelledInThePeriod_WithOdometerDistance_AndPaidRevenue()
    {
        var paidOrder = Guid.NewGuid();
        var unpaidOrder = Guid.NewGuid();
        var trips = new[]
        {
            Trip(Light, Kasun, "completed", Colombo("2026-12-02", "08:00"), Colombo("2026-12-02", "08:10"),
                Colombo("2026-12-02", "13:00"), startKm: 100_000, endKm: 100_116, orderId: paidOrder),
            Trip(Heavy, Ruwan, "completed", Colombo("2026-12-03", "08:00"), Colombo("2026-12-03", "08:00"),
                Colombo("2026-12-03", "15:00"), startKm: 200_000, endKm: 200_250, orderId: unpaidOrder),
            // Completed in November: not in December's numbers.
            Trip(Light, Kasun, "completed", Colombo("2026-11-30", "08:00"), Colombo("2026-11-30", "08:00"),
                Colombo("2026-11-30", "12:00"), startKm: 99_000, endKm: 99_100),
            Trip(Heavy, Ruwan, "cancelled", Colombo("2026-12-05", "08:00"), cancelled: Colombo("2026-12-04", "10:00")),
            Trip(Light, Kasun, "assigned", Colombo("2026-12-20", "08:00")),
        };
        var amounts = new[]
        {
            new ReportOrderAmount(paidOrder, Guid.NewGuid(), 34_200m, IsPaid: true),
            new ReportOrderAmount(unpaidOrder, Guid.NewGuid(), 80_000m, IsPaid: false),
        };

        var report = ReportBuilders.TripSummary(Inputs(trips, amounts));

        Assert.Equal("2", Stat(report, "Trips completed"));
        Assert.Equal("1", Stat(report, "Trips cancelled"));
        Assert.Equal("366 km", Stat(report, "Distance driven"));
        Assert.Equal("LKR 34K", Stat(report, "Revenue"));
        Assert.Equal(["Light · 5 t", "1", "116 km", "34,200", "0"], Row(report, "Light · 5 t"));
        Assert.Equal(["Heavy · 14 t", "1", "250 km", "0", "1"], Row(report, "Heavy · 14 t"));
        Assert.Equal(["Total", "2", "366 km", "34,200", "1"], report.Table.Total!.Cells.Select(c => c.Text));
        Assert.Equal(366m, report.Table.Total.Cells[2].Number);
    }

    [Fact]
    public void TripSummary_ChartHasOneBarPerDay_CountingCompletionsOnTheirSriLankanDay()
    {
        // 00:30 on 2 Dec in Colombo is still 1 Dec in UTC.
        var trips = new[] { Trip(Light, Kasun, "completed", Colombo("2026-12-01", "20:00"), completed: Colombo("2026-12-02", "00:30")) };

        var chart = ReportBuilders.TripSummary(Inputs(trips)).Chart;

        Assert.Equal(31, chart.Bars.Count);
        Assert.Equal(0, chart.Bars[0].Value);
        Assert.Equal(1, chart.Bars[1].Value);
    }

    // ---- Vehicle utilisation -------------------------------------------------------------------------------------

    [Fact]
    public void VehicleUtilisation_CountsDaysOnStartedTrips_UpToToday()
    {
        var trips = new[]
        {
            // Two days on the road (2–3 Dec).
            Trip(Light, Kasun, "completed", Colombo("2026-12-02", "08:00"), Colombo("2026-12-02", "08:00"), Colombo("2026-12-03", "18:00")),
            // Still running since 16 Dec: 16 and 17 Dec count, nothing after today.
            Trip(Heavy, Ruwan, "in-progress", Colombo("2026-12-16", "08:00"), Colombo("2026-12-16", "09:00")),
            // Never started: not a day on a trip.
            Trip(Heavy, Ruwan, "assigned", Colombo("2026-12-10", "08:00")),
        };

        var report = ReportBuilders.VehicleUtilisation(Inputs(trips));

        Assert.Equal("4", Stat(report, "Days on trips"));
        // 2 available vehicles × 17 counted days − 4 days on trips.
        Assert.Equal("30", Stat(report, "Idle days"));
        Assert.Equal("1", Stat(report, "In maintenance now"));
        // 4 ÷ (3 vehicles × 17 days) = 7.8%.
        Assert.Equal("8%", Stat(report, "Fleet utilisation"));
        Assert.Equal(["Heavy · 9 t", "1", "0", "0", "1"], Row(report, "Heavy · 9 t"));
        // Bars are days: the light truck on 2 Dec, the heavy one on 17 Dec (today), nothing after today.
        Assert.Equal(1, report.Chart.Bars[1].Value);
        Assert.Equal(1, report.Chart.Bars[16].Value);
        Assert.Equal(0, report.Chart.Bars[17].Value);
    }

    // ---- Driver activity -----------------------------------------------------------------------------------------

    [Fact]
    public void DriverActivity_CountsTripsDistanceLateStartsAndCancellations()
    {
        var trips = new[]
        {
            // On time (within 15 minutes).
            Trip(Light, Kasun, "completed", Colombo("2026-12-02", "08:00"), Colombo("2026-12-02", "08:14"),
                Colombo("2026-12-02", "13:00"), startKm: 1000, endKm: 1100),
            // Late by 40 minutes.
            Trip(Light, Kasun, "completed", Colombo("2026-12-04", "08:00"), Colombo("2026-12-04", "08:40"),
                Colombo("2026-12-04", "13:00"), startKm: 1100, endKm: 1300),
            Trip(Heavy, Ruwan, "cancelled", Colombo("2026-12-06", "08:00"), cancelled: Colombo("2026-12-05", "09:00")),
        };

        var report = ReportBuilders.DriverActivity(Inputs(trips));

        Assert.Equal("1", Stat(report, "Active drivers"));
        Assert.Equal("Of 3 on the roster", report.Stats[0].Note);
        Assert.Equal("2", Stat(report, "Trips per driver"));
        Assert.Equal("300 km", Stat(report, "Distance per driver"));
        Assert.Equal("50%", Stat(report, "On-time starts"));
        Assert.Equal(["Kasun Jayasinghe", "2", "300 km", "1", "0"], Row(report, "Kasun Jayasinghe"));
        Assert.Equal(["Ruwan Silva", "0", "0 km", "0", "1"], Row(report, "Ruwan Silva"));
        Assert.Equal("KJ", Assert.Single(report.Chart.Bars).Label);
    }

    [Fact]
    public void DriverActivity_SaysSo_WhenNoTripStarted()
    {
        var report = ReportBuilders.DriverActivity(Inputs());

        Assert.Equal("—", Stat(report, "On-time starts"));
        Assert.Empty(report.Table.Rows);
        Assert.Null(report.Table.Total);
    }

    // ---- Orders and payments -------------------------------------------------------------------------------------

    private static ReportOrder Order(string status, string payment, decimal? total, int minutesToQuote = 60, bool accepted = false)
    {
        var submitted = Colombo("2026-12-03", "09:00");
        DateTimeOffset? sent = total is null ? null : submitted.AddMinutes(minutesToQuote);
        return new ReportOrder(Guid.NewGuid(), "ORD-1", Guid.NewGuid(), "Kandy Builders", status, payment, submitted, sent,
            accepted ? sent!.Value.AddHours(1) : null, total);
    }

    [Fact]
    public void OrdersPayments_GroupsOrdersByPaymentFirst()
    {
        var orders = new[]
        {
            Order("trip-scheduled", "paid", 30_000m, accepted: true),
            // Cancelled after payment: the refund is still to be processed, so it counts as paid.
            Order("cancelled", "paid", 20_000m, accepted: true),
            Order("accepted", "awaiting-payment", 10_000m, accepted: true),
            Order("quoted", "not-due", 5_000m, minutesToQuote: 180),
            Order("declined", "no-payment", 7_000m),
            Order("pending-review", "not-due", null),
        };

        var report = ReportBuilders.OrdersPayments(Inputs(orders: orders));

        Assert.Equal("6", Stat(report, "Orders received"));
        Assert.Equal("5", Stat(report, "Quotations sent"));
        Assert.Equal("Median 1 h to quote", report.Stats[1].Note);
        Assert.Equal("3", Stat(report, "Accepted"));
        Assert.Equal("60% of quotations", report.Stats[2].Note);
        Assert.Equal("LKR 50K", Stat(report, "Paid"));
        Assert.Equal(["Paid", "2", "50,000", "33%"], Row(report, "Paid"));
        Assert.Equal(["Not quoted yet", "1", "—", "17%"], Row(report, "Not quoted yet"));
        Assert.Equal(["Cancelled", "0", "—", "0%"], Row(report, "Cancelled"));
        Assert.Equal(["Total", "6", "72,000", "100%"], report.Table.Total!.Cells.Select(c => c.Text));
    }

    [Theory]
    [InlineData("Kasun Jayasinghe", "KJ")]
    [InlineData("Ruwan", "RU")]
    [InlineData("nimal de silva perera", "NP")]
    public void Initials_TakeFirstAndLastNames(string name, string expected) =>
        Assert.Equal(expected, ReportBuilders.Initials(name));
}
