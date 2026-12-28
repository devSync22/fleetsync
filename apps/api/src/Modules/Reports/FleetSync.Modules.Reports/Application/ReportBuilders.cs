using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Reports.Application.Common;
using FleetSync.Modules.Trips.Contracts;
using static FleetSync.Modules.Reports.Application.Common.ReportText;

namespace FleetSync.Modules.Reports.Application;

/// <summary>
/// Everything a report is built from, already narrowed by the base and customer filters where they apply
/// (reports-plan.md §1). Built by <see cref="ReportService"/>; the builders below only compute.
/// </summary>
/// <param name="Trips">Trips of the window (<see cref="ITripsForReports"/>), filtered.</param>
/// <param name="Vehicles">Every vehicle a trip used, retired ones too, by id.</param>
/// <param name="Fleet">The fleet today (not retired), filtered by base.</param>
/// <param name="OrderAmounts">Fare and payment of the trips' orders, by order id.</param>
/// <param name="Orders">Orders submitted in the window, filtered by customer.</param>
/// <param name="ActiveDrivers">The driver roster (active accounts).</param>
/// <param name="Names">Names of the drivers on the trips, by user id.</param>
internal sealed record ReportInputs(
    ReportPeriod Period,
    DateTimeOffset Now,
    IReadOnlyList<ReportTrip> Trips,
    IReadOnlyDictionary<Guid, VehicleInfo> Vehicles,
    IReadOnlyList<VehicleInfo> Fleet,
    IReadOnlyDictionary<Guid, ReportOrderAmount> OrderAmounts,
    IReadOnlyList<ReportOrder> Orders,
    IReadOnlyList<StaffDriverRef> ActiveDrivers,
    IReadOnlyDictionary<Guid, string> Names);

/// <summary>A driver on the roster.</summary>
internal sealed record StaffDriverRef(Guid UserId, string FullName);

/// <summary>The part of a report that depends on its type.</summary>
internal sealed record ReportBody(IReadOnlyList<ReportStat> Stats, ReportChart Chart, ReportTable Table);

/// <summary>The four reports (reports-plan.md §1). Pure functions of <see cref="ReportInputs"/>.</summary>
internal static class ReportBuilders
{
    /// <summary>A start later than this after the planned start is a late start.</summary>
    public static readonly TimeSpan LateStartGrace = TimeSpan.FromMinutes(15);

    private static readonly VehicleType[] VehicleTypes = [VehicleType.Light5t, VehicleType.Heavy9t, VehicleType.Heavy14t];

    // ---- Trip summary --------------------------------------------------------------------------------------------

    public static ReportBody TripSummary(ReportInputs input)
    {
        var period = input.Period;
        var completed = input.Trips.Where(t => t.Status == "completed" && period.Contains(t.CompletedAt)).ToList();
        var cancelled = input.Trips.Where(t => t.Status == "cancelled" && period.Contains(t.CancelledAt)).ToList();

        var paidOrders = completed.Select(t => t.OrderId).Distinct()
            .Select(id => input.OrderAmounts.GetValueOrDefault(id))
            .Where(a => a is { IsPaid: true })
            .ToList();
        var revenue = paidOrders.Sum(a => a!.Total ?? 0m);
        var distance = completed.Sum(Distance);
        var vehiclesUsed = completed.Select(t => t.VehicleId).Where(id => id is not null).Distinct().Count();
        var withoutReading = completed.Count(t => t.StartOdometerKm is null || t.EndOdometerKm is null);

        var stats = new List<ReportStat>
        {
            new("Trips completed", Count(completed.Count), $"With {Plural(vehiclesUsed, "vehicle", "vehicles")}"),
            new("Trips cancelled", Count(cancelled.Count), Closed(completed.Count, cancelled.Count)),
            new("Distance driven", Km(distance),
                withoutReading == 0 ? "From odometer readings" : $"From odometer readings · {withoutReading} missing"),
            new("Revenue", LkrShort(revenue), $"{Plural(paidOrders.Count, "paid order", "paid orders")}"),
        };

        var chart = new ReportChart(
            "Trips completed per day" + (period.TotalDays > 31 ? " (by week)" : string.Empty),
            "trips",
            period.Buckets()
                .Select(b => new ReportBar(b.Label, completed.Count(t => b.Contains(LocalTime.DayOf(t.CompletedAt!.Value)))))
                .ToList());

        var rows = VehicleTypes.Select(type =>
        {
            var done = completed.Where(t => TypeOf(t, input) == type).ToList();
            var km = done.Sum(Distance);
            var money = done.Select(t => t.OrderId).Distinct()
                .Select(id => input.OrderAmounts.GetValueOrDefault(id))
                .Where(a => a is { IsPaid: true })
                .Sum(a => a!.Total ?? 0m);
            var lost = cancelled.Count(t => TypeOf(t, input) == type);
            return new ReportRow([
                ReportCell.Of(ReportTypes.VehicleTypeLabel(type)),
                ReportCell.Num(done.Count, Count(done.Count)),
                ReportCell.Num(km, Km(km)),
                ReportCell.Num(money, Lkr(money)),
                ReportCell.Num(lost, Count(lost)),
            ]);
        }).ToList();

        var total = new ReportRow([
            ReportCell.Of("Total"),
            ReportCell.Num(completed.Count, Count(completed.Count)),
            ReportCell.Num(distance, Km(distance)),
            ReportCell.Num(revenue, Lkr(revenue)),
            ReportCell.Num(cancelled.Count, Count(cancelled.Count)),
        ]);

        return new ReportBody(
            stats,
            chart,
            new ReportTable(["Vehicle type", "Trips", "Distance", "Revenue (LKR)", "Cancelled"], rows, total));
    }

    // ---- Vehicle utilisation -------------------------------------------------------------------------------------

    public static ReportBody VehicleUtilisation(ReportInputs input)
    {
        var period = input.Period;
        var fleet = input.Fleet;
        var days = period.CountedDays;
        var tripDays = fleet.ToDictionary(v => v.Id, v => DaysOnTrips(v.Id, input));

        var available = fleet.Where(v => v.Status == VehicleStatus.Available).ToList();
        var inMaintenance = fleet.Count(v => v.Status is VehicleStatus.UnderMaintenance or VehicleStatus.OutOfService);
        var totalTripDays = tripDays.Values.Sum(d => d.Count);
        var idleDays = available.Sum(v => Math.Max(0, days - tripDays[v.Id].Count));

        var stats = new List<ReportStat>
        {
            new("Fleet utilisation", Percent(totalTripDays, (decimal)fleet.Count * days), "Days on trips ÷ vehicle days"),
            new("Days on trips", Count(totalTripDays), $"Across {Plural(fleet.Count, "vehicle", "vehicles")}"),
            new("Idle days", Count(idleDays), "Available, no trip"),
            new("In maintenance now", Count(inMaintenance), "Under maintenance or out of service today"),
        };

        var buckets = period.Buckets();
        var weekly = period.TotalDays > 31;
        var chart = new ReportChart(
            weekly ? "Vehicles on trips per day (weekly average)" : "Vehicles on trips per day",
            "vehicles",
            buckets.Select(b =>
            {
                var countedInBucket = Enumerable.Range(0, b.Days).Select(b.First.AddDays).Where(d => d <= period.LastCountedDay).ToList();
                var vehicleDays = tripDays.Values.Sum(set => set.Count(b.Contains));
                var value = !weekly ? vehicleDays
                    : countedInBucket.Count == 0 ? 0m : Math.Round((decimal)vehicleDays / countedInBucket.Count, 1);
                return new ReportBar(b.Label, value);
            }).ToList());

        var rows = VehicleTypes.Select(type =>
        {
            var ofType = fleet.Where(v => v.VehicleType == type).ToList();
            var onTrips = ofType.Sum(v => tripDays[v.Id].Count);
            var idle = ofType.Where(v => v.Status == VehicleStatus.Available).Sum(v => Math.Max(0, days - tripDays[v.Id].Count));
            var service = ofType.Count(v => v.Status is VehicleStatus.UnderMaintenance or VehicleStatus.OutOfService);
            return new ReportRow([
                ReportCell.Of(ReportTypes.VehicleTypeLabel(type)),
                ReportCell.Num(ofType.Count, Count(ofType.Count)),
                ReportCell.Num(onTrips, Count(onTrips)),
                ReportCell.Num(idle, Count(idle)),
                ReportCell.Num(service, Count(service)),
            ]);
        }).ToList();

        var total = new ReportRow([
            ReportCell.Of("Total"),
            ReportCell.Num(fleet.Count, Count(fleet.Count)),
            ReportCell.Num(totalTripDays, Count(totalTripDays)),
            ReportCell.Num(idleDays, Count(idleDays)),
            ReportCell.Num(inMaintenance, Count(inMaintenance)),
        ]);

        return new ReportBody(
            stats,
            chart,
            new ReportTable(["Vehicle type", "Vehicles", "Days on trips", "Idle days", "In maintenance now"], rows, total));
    }

    /// <summary>
    /// The counted days on which the vehicle was on a trip that started: from the start to the completion, or to now
    /// while it is still running (reports-plan.md §1).
    /// </summary>
    internal static HashSet<DateOnly> DaysOnTrips(Guid vehicleId, ReportInputs input)
    {
        var period = input.Period;
        var days = new HashSet<DateOnly>();
        foreach (var trip in input.Trips.Where(t => t.VehicleId == vehicleId && t.StartedAt is not null))
        {
            var end = trip.CompletedAt ?? trip.CancelledAt ?? input.Now;
            var first = LocalTime.DayOf(trip.StartedAt!.Value);
            var last = LocalTime.DayOf(end);
            for (var day = first < period.From ? period.From : first; day <= last && day <= period.LastCountedDay; day = day.AddDays(1))
            {
                days.Add(day);
            }
        }

        return days;
    }

    // ---- Driver activity -----------------------------------------------------------------------------------------

    public static ReportBody DriverActivity(ReportInputs input)
    {
        var period = input.Period;
        var trips = input.Trips.Where(t => t.DriverUserId is not null).ToList();

        var activity = trips
            .GroupBy(t => t.DriverUserId!.Value)
            .Select(g =>
            {
                var completed = g.Where(t => t.Status == "completed" && period.Contains(t.CompletedAt)).ToList();
                var started = g.Where(t => period.Contains(t.StartedAt)).ToList();
                return new DriverLine(
                    g.Key,
                    input.Names.GetValueOrDefault(g.Key)
                        ?? input.ActiveDrivers.FirstOrDefault(d => d.UserId == g.Key)?.FullName
                        ?? "Unknown driver",
                    completed.Count,
                    completed.Sum(Distance),
                    started.Count,
                    started.Count(t => t.StartedAt > t.PlannedStart + LateStartGrace),
                    g.Count(t => t.Status == "cancelled" && period.Contains(t.CancelledAt)));
            })
            .Where(d => d.Trips > 0 || d.Started > 0 || d.Cancelled > 0)
            .OrderByDescending(d => d.Trips).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var active = activity.Where(d => d.Trips > 0).ToList();
        var totalTrips = active.Sum(d => d.Trips);
        var totalKm = active.Sum(d => d.Km);
        var started = activity.Sum(d => d.Started);
        var late = activity.Sum(d => d.Late);

        var stats = new List<ReportStat>
        {
            new("Active drivers", Count(active.Count), $"Of {Count(input.ActiveDrivers.Count)} on the roster"),
            new("Trips per driver", active.Count == 0 ? "0" : OneDecimal((decimal)totalTrips / active.Count), "Average, active drivers"),
            new("Distance per driver", Km(active.Count == 0 ? 0 : Math.Round((decimal)totalKm / active.Count)), "Average, active drivers"),
            new("On-time starts", started == 0 ? "—" : Percent(started - late, started),
                started == 0 ? "No trips started" : late == 0 ? "No late starts" : Plural(late, "late start", "late starts")),
        };

        var chart = new ReportChart(
            "Trips per driver (top 10)",
            "trips",
            active.Take(10).Select(d => new ReportBar(Initials(d.Name), d.Trips)).ToList());

        var rows = activity.Select(d => new ReportRow([
            ReportCell.Of(d.Name),
            ReportCell.Num(d.Trips, Count(d.Trips)),
            ReportCell.Num(d.Km, Km(d.Km)),
            ReportCell.Num(d.Late, Count(d.Late)),
            ReportCell.Num(d.Cancelled, Count(d.Cancelled)),
        ])).ToList();

        var total = activity.Count == 0 ? null : new ReportRow([
            ReportCell.Of("Total"),
            ReportCell.Num(totalTrips, Count(totalTrips)),
            ReportCell.Num(totalKm, Km(totalKm)),
            ReportCell.Num(late, Count(late)),
            ReportCell.Num(activity.Sum(d => d.Cancelled), Count(activity.Sum(d => d.Cancelled))),
        ]);

        return new ReportBody(
            stats,
            chart,
            new ReportTable(["Driver", "Trips", "Distance", "Late starts", "Cancelled"], rows, total));
    }

    private sealed record DriverLine(Guid UserId, string Name, int Trips, int Km, int Started, int Late, int Cancelled);

    // ---- Orders and payments -------------------------------------------------------------------------------------

    public static ReportBody OrdersPayments(ReportInputs input)
    {
        var period = input.Period;
        var orders = input.Orders;
        var quoted = orders.Where(o => o.QuotationSentAt is not null).ToList();
        var accepted = orders.Count(o => o.AcceptedAt is not null);
        var paid = orders.Where(o => o.PaymentStatus == "paid").ToList();
        var awaiting = orders.Count(o => o.PaymentStatus == "awaiting-payment");
        var waiting = orders.Count(o => o.Status == "pending-review");

        var quoteTimes = quoted.Select(o => o.QuotationSentAt!.Value - o.SubmittedAt).Order().ToList();
        var median = quoteTimes.Count == 0 ? (TimeSpan?)null
            : quoteTimes.Count % 2 == 1 ? quoteTimes[quoteTimes.Count / 2]
            : (quoteTimes[quoteTimes.Count / 2 - 1] + quoteTimes[quoteTimes.Count / 2]) / 2;

        var stats = new List<ReportStat>
        {
            new("Orders received", Count(orders.Count), waiting == 0 ? "All reviewed" : $"{Count(waiting)} waiting for a quotation"),
            new("Quotations sent", Count(quoted.Count), median is { } m ? $"Median {Duration(m)} to quote" : "None sent yet"),
            new("Accepted", Count(accepted), $"{Percent(accepted, quoted.Count)} of quotations"),
            new("Paid", LkrShort(paid.Sum(o => o.QuotedTotal ?? 0m)),
                $"{Plural(paid.Count, "order", "orders")} · {Count(awaiting)} awaiting"),
        };

        var chart = new ReportChart(
            "Orders received per day" + (period.TotalDays > 31 ? " (by week)" : string.Empty),
            "orders",
            period.Buckets()
                .Select(b => new ReportBar(b.Label, orders.Count(o => b.Contains(LocalTime.DayOf(o.SubmittedAt)))))
                .ToList());

        var groups = orders.GroupBy(PaymentGroup).ToDictionary(g => g.Key, g => g.ToList());
        var rows = PaymentGroups.Select(name =>
        {
            var inGroup = groups.GetValueOrDefault(name) ?? [];
            var value = inGroup.Sum(o => o.QuotedTotal ?? 0m);
            var hasValue = inGroup.Any(o => o.QuotedTotal is not null);
            return new ReportRow([
                ReportCell.Of(name),
                ReportCell.Num(inGroup.Count, Count(inGroup.Count)),
                hasValue ? ReportCell.Num(value, Lkr(value)) : ReportCell.Of("—"),
                ReportCell.Of(Percent(inGroup.Count, orders.Count)),
            ]);
        }).ToList();

        var totalValue = orders.Sum(o => o.QuotedTotal ?? 0m);
        var total = new ReportRow([
            ReportCell.Of("Total"),
            ReportCell.Num(orders.Count, Count(orders.Count)),
            ReportCell.Num(totalValue, Lkr(totalValue)),
            ReportCell.Of(orders.Count == 0 ? "0%" : "100%"),
        ]);

        return new ReportBody(
            stats,
            chart,
            new ReportTable(["Status", "Orders", "Value (LKR)", "Share"], rows, total));
    }

    private static readonly string[] PaymentGroups =
    [
        "Paid", "Awaiting payment", "Payment failed", "Refunded", "Quoted, not answered", "Declined or expired",
        "Cancelled", "Not quoted yet",
    ];

    /// <summary>
    /// Which row an order counts in. Payment first, so a cancelled order that was paid (refund still to be processed,
    /// trips-availability-plan.md §6) shows under Paid.
    /// </summary>
    internal static string PaymentGroup(ReportOrder order) => (order.PaymentStatus, order.Status) switch
    {
        ("paid", _) => "Paid",
        ("refunded", _) => "Refunded",
        (_, "cancelled") => "Cancelled",
        (_, "declined" or "quotation-expired") => "Declined or expired",
        ("awaiting-payment", _) => "Awaiting payment",
        ("payment-failed", _) => "Payment failed",
        (_, "quoted") => "Quoted, not answered",
        _ => "Not quoted yet",
    };

    // ---- Shared --------------------------------------------------------------------------------------------------

    /// <summary>End − start odometer of a completed trip; 0 when a reading is missing.</summary>
    internal static int Distance(ReportTrip trip) =>
        trip is { StartOdometerKm: { } start, EndOdometerKm: { } end } && end >= start ? end - start : 0;

    /// <summary>The type of the vehicle that ran the trip, or the quoted type when it had none.</summary>
    private static VehicleType TypeOf(ReportTrip trip, ReportInputs input) =>
        trip.VehicleId is { } id && input.Vehicles.TryGetValue(id, out var vehicle)
            ? vehicle.VehicleType
            : trip.RequiredVehicleType switch
            {
                "heavy-14" => VehicleType.Heavy14t,
                "heavy-9" => VehicleType.Heavy9t,
                _ => VehicleType.Light5t,
            };

    private static string Closed(int completed, int cancelled) =>
        completed + cancelled == 0 ? "No trips closed" : $"{Percent(cancelled, completed + cancelled)} of trips closed";

    /// <summary>"Kasun Jayasinghe" → "KJ".</summary>
    internal static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}",
        };
    }
}
