using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Reports.Application.Common;
using FleetSync.Modules.Reports.Domain;
using FleetSync.Modules.Trips.Contracts;

namespace FleetSync.Modules.Reports.Application;

/// <summary>
/// Builds a report: reads trips, orders, vehicles and staff through their contracts, applies the base and customer
/// filters where they mean something (reports-plan.md §1), then hands the data to <see cref="ReportBuilders"/>.
/// </summary>
internal sealed class ReportService(
    ITripsForReports trips,
    IOrdersForReports orders,
    IVehicleDirectory vehicles,
    IStaffDirectory staff,
    TimeProvider clock)
{
    private const string UnknownPerson = "Coordinator";

    public async Task<ReportOptionsResponse> GetOptionsAsync(CancellationToken cancellationToken)
    {
        var fleet = await vehicles.ListVehiclesAsync(cancellationToken);
        var customers = await orders.ListCustomersAsync(cancellationToken);
        return new ReportOptionsResponse(
            fleet.Select(v => v.HomeBase).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            customers.Select(c => new ReportCustomerOption(c.CustomerUserId, c.Name)).ToList());
    }

    public async Task<Result<ReportResponse>> GenerateAsync(
        string type, ReportQuery query, Guid userId, CancellationToken cancellationToken)
    {
        if (!ReportTypes.TryParse(type, out var reportType))
        {
            return ReportErrors.UnknownType(type);
        }

        return await GenerateAsync(reportType, query.From!.Value, query.To!.Value, query.Base, query.CustomerId, userId, cancellationToken);
    }

    public async Task<ReportResponse> GenerateAsync(
        ReportType type, DateOnly from, DateOnly to, string? homeBase, Guid? customerId, Guid userId,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var period = new ReportPeriod(from, to, LocalTime.DayOf(now));
        var baseFilter = string.IsNullOrWhiteSpace(homeBase) ? null : homeBase.Trim();

        var usesBase = type != ReportType.OrdersPayments;
        var usesCustomer = type != ReportType.VehicleUtilisation;

        var input = await LoadAsync(type, period, now, usesBase ? baseFilter : null, usesCustomer ? customerId : null, cancellationToken);
        var body = type switch
        {
            ReportType.TripSummary => ReportBuilders.TripSummary(input),
            ReportType.VehicleUtilisation => ReportBuilders.VehicleUtilisation(input),
            ReportType.DriverActivity => ReportBuilders.DriverActivity(input),
            ReportType.OrdersPayments => ReportBuilders.OrdersPayments(input),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

        var customerName = customerId is { } id
            ? (await orders.ListCustomersAsync(cancellationToken)).FirstOrDefault(c => c.CustomerUserId == id)?.Name ?? "Unknown customer"
            : null;
        var scope = $"{baseFilter ?? "all bases"}, {customerName ?? "all customers"}";
        var note = (usesBase, usesCustomer) switch
        {
            (false, _) when baseFilter is not null => "Orders have no base, so the base filter doesn't apply.",
            (_, false) when customerId is not null => "Vehicle utilisation covers the whole fleet, so the customer filter doesn't apply.",
            _ => null,
        };

        var generatedBy = (await staff.FindUsersAsync([userId], cancellationToken)).FirstOrDefault()?.FullName ?? UnknownPerson;

        return new ReportResponse(
            ReportTypes.Name(type),
            ReportTypes.Title(type),
            from,
            to,
            period.Label,
            scope,
            note,
            now,
            generatedBy,
            body.Stats,
            body.Chart,
            body.Table);
    }

    private async Task<ReportInputs> LoadAsync(
        ReportType type, ReportPeriod period, DateTimeOffset now, string? homeBase, Guid? customerId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReportTrip> tripList = [];
        IReadOnlyList<ReportOrder> orderList = [];
        IReadOnlyList<VehicleInfo> fleet = [];
        var vehiclesById = new Dictionary<Guid, VehicleInfo>();
        var amounts = new Dictionary<Guid, ReportOrderAmount>();
        IReadOnlyList<StaffDriverRef> roster = [];
        var names = new Dictionary<Guid, string>();

        if (type == ReportType.OrdersPayments)
        {
            orderList = await orders.ListOrdersAsync(period.Start, period.End, cancellationToken);
            if (customerId is { } customer)
            {
                orderList = orderList.Where(o => o.CustomerUserId == customer).ToList();
            }
        }
        else
        {
            tripList = await trips.ListTripsAsync(period.Start, period.End, cancellationToken);

            var allVehicles = await vehicles.ListVehiclesAsync(cancellationToken);
            foreach (var vehicle in allVehicles)
            {
                vehiclesById[vehicle.Id] = vehicle;
            }

            // Trips keep their vehicle even after it is retired.
            var missing = tripList.Select(t => t.VehicleId).OfType<Guid>().Where(id => !vehiclesById.ContainsKey(id)).Distinct().ToList();
            foreach (var vehicle in await vehicles.FindVehiclesAsync(missing, cancellationToken))
            {
                vehiclesById[vehicle.Id] = vehicle;
            }

            fleet = homeBase is null
                ? allVehicles
                : allVehicles.Where(v => string.Equals(v.HomeBase, homeBase, StringComparison.OrdinalIgnoreCase)).ToList();

            if (homeBase is not null)
            {
                tripList = tripList
                    .Where(t => t.VehicleId is { } id && vehiclesById.TryGetValue(id, out var v)
                                && string.Equals(v.HomeBase, homeBase, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            foreach (var amount in await orders.GetOrderAmountsAsync(tripList.Select(t => t.OrderId).Distinct().ToList(), cancellationToken))
            {
                amounts[amount.OrderId] = amount;
            }

            if (customerId is { } customer)
            {
                tripList = tripList.Where(t => amounts.TryGetValue(t.OrderId, out var a) && a.CustomerUserId == customer).ToList();
            }

            if (type == ReportType.DriverActivity)
            {
                roster = (await staff.ListActiveDriversAsync(cancellationToken))
                    .Select(d => new StaffDriverRef(d.UserId, d.FullName))
                    .ToList();
                var driverIds = tripList.Select(t => t.DriverUserId).OfType<Guid>().Distinct().ToList();
                foreach (var user in await staff.FindUsersAsync(driverIds, cancellationToken))
                {
                    names[user.UserId] = user.FullName;
                }
            }
        }

        return new ReportInputs(period, now, tripList, vehiclesById, fleet, amounts, orderList, roster, names);
    }
}
