using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Trips.Contracts;

namespace FleetSync.Modules.Orders.Application.CustomerDashboard;

/// <summary>Who the dashboard greets: the signed-in customer's name (the web takes the first word) and company.</summary>
internal sealed record DashboardCustomerResponse(string FullName, string CompanyName);

/// <summary>
/// The four KPI cards, as numbers (the web writes the captions). <see cref="CompletedThisMonthUnpaid"/> gives the
/// "All paid" / "N awaiting payment" caption under <see cref="CompletedThisMonth"/>.
/// </summary>
internal sealed record DashboardKpisResponse(
    int OpenOrders,
    int QuotationsToReview,
    int TripsInProgress,
    int CompletedThisMonth,
    int CompletedThisMonthUnpaid);

/// <summary>The quotation banner: the awaiting quotation that expires soonest.</summary>
internal sealed record DashboardQuotationResponse(
    string OrderNumber,
    string QuotationNumber,
    string PickupCity,
    string DestinationCity,
    decimal Total,
    DateTimeOffset ValidUntil);

/// <summary>One row of the dashboard's My orders card (raw values, like My orders).</summary>
internal sealed record DashboardOrderResponse(
    string OrderNumber,
    DateTimeOffset CreatedAt,
    string PickupCity,
    string DestinationCity,
    string CargoType,
    decimal WeightKg,
    OrderStatus Status);

/// <summary>
/// The "Trip in progress" card. The step times come from the order's own history; vehicle plate, driver name and
/// planned window from the trip (<c>ITripsForCustomers</c>, Trips.Contracts). Those four are null when the trip can't be
/// found, and vehicle and driver also when the vehicle or the driver's account can't be.
/// </summary>
internal sealed record DashboardTripResponse(
    string OrderNumber,
    string? TripNumber,
    string PickupCity,
    string DestinationCity,
    DateTimeOffset? AssignedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? VehiclePlate,
    string? DriverName,
    DateTimeOffset? PlannedStart,
    DateTimeOffset? PlannedEnd);

/// <summary>
/// One row of Recent payments. <see cref="InvoiceId"/> is the order's invoice number ("INV-2026-000001") from the
/// Payments module, null while it has none.
/// </summary>
internal sealed record DashboardPaymentResponse(string OrderNumber, DateTimeOffset PaidAt, decimal Amount, string? InvoiceId);

/// <summary><c>GET /api/customer/dashboard</c>: everything the customer dashboard shows, from one call.</summary>
internal sealed record CustomerDashboardResponse(
    DashboardCustomerResponse Customer,
    DashboardKpisResponse Kpis,
    DashboardQuotationResponse? SoonestQuotation,
    IReadOnlyList<DashboardOrderResponse> LatestOrders,
    DashboardTripResponse? ActiveTrip,
    IReadOnlyList<DashboardPaymentResponse> RecentPayments);

/// <summary>An order's step times for the trip card, from its history.</summary>
internal sealed record DashboardStepTimes(DateTimeOffset? AssignedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt);

/// <summary>The dashboard's counting and mapping rules, as pure functions (unit-tested on their own).</summary>
internal static class CustomerDashboardRules
{
    /// <summary>How many orders the My orders card shows.</summary>
    public const int LatestOrderCount = 4;

    /// <summary>How many payments the Recent payments card shows.</summary>
    public const int RecentPaymentCount = 2;

    /// <summary>"Open orders": not yet completed, declined, expired or cancelled (the web's OPEN_STATUSES).</summary>
    public static readonly IReadOnlyList<OrderStatus> OpenStatuses =
    [
        OrderStatus.PendingReview,
        OrderStatus.Quoted,
        OrderStatus.Accepted,
        OrderStatus.TripScheduled,
        OrderStatus.InProgress,
    ];

    /// <summary>
    /// The UTC instants where the Sri Lankan calendar month containing <paramref name="now"/> starts and ends (end
    /// exclusive). "Completed this month" counts orders closed in that range.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset End) MonthBounds(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, LocalTime.Zone);
        var first = new DateOnly(local.Year, local.Month, 1);
        return (LocalTime.At(first, TimeOnly.MinValue), LocalTime.At(first.AddMonths(1), TimeOnly.MinValue));
    }

    /// <summary>The KPI numbers from the per-status order counts and the other counts.</summary>
    public static DashboardKpisResponse Kpis(
        IReadOnlyDictionary<OrderStatus, int> ordersByStatus,
        int quotationsToReview,
        int completedThisMonth,
        int completedThisMonthPaid) => new(
        OpenStatuses.Sum(status => ordersByStatus.GetValueOrDefault(status)),
        quotationsToReview,
        ordersByStatus.GetValueOrDefault(OrderStatus.InProgress),
        completedThisMonth,
        completedThisMonth - completedThisMonthPaid);

    /// <summary>
    /// The trip card's steps from an order's history: the latest trip-scheduled (Assigned), trip-started and
    /// delivered (Completed) entries; null for a step that hasn't happened.
    /// </summary>
    public static DashboardStepTimes StepTimes(IEnumerable<(OrderEventType Type, DateTimeOffset OccurredAt)> history)
    {
        var events = history.ToList();
        DateTimeOffset? Latest(OrderEventType type) =>
            events.Where(e => e.Type == type).Select(e => (DateTimeOffset?)e.OccurredAt).Max();

        return new DashboardStepTimes(
            Latest(OrderEventType.TripScheduled),
            Latest(OrderEventType.TripStarted),
            Latest(OrderEventType.Delivered));
    }

    /// <summary>
    /// The trip card for an order in progress: route and step times from the order, vehicle, driver and planned window
    /// from its trip. The trip's own number wins over the one the order recorded (they differ only after a re-created
    /// trip); without a trip the four trip fields are null.
    /// </summary>
    public static DashboardTripResponse ActiveTrip(
        string orderNumber,
        string? orderTripNumber,
        string pickupCity,
        string destinationCity,
        DashboardStepTimes steps,
        CustomerTrip? trip) => new(
        orderNumber,
        trip?.TripNumber ?? orderTripNumber,
        pickupCity,
        destinationCity,
        steps.AssignedAt,
        steps.StartedAt,
        steps.CompletedAt,
        trip?.VehiclePlate,
        trip?.DriverName,
        trip?.PlannedStart,
        trip?.PlannedEnd);

    /// <summary>The dashboard for a company with no orders yet: zeros, nulls and empty lists.</summary>
    public static CustomerDashboardResponse Empty(DashboardCustomerResponse customer) => new(
        customer,
        new DashboardKpisResponse(0, 0, 0, 0, 0),
        null,
        [],
        null,
        []);
}
