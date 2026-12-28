using System.Data.Common;
using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Orders.Contracts;

/// <summary>
/// What the Trips module needs from Orders (trips-availability-plan.md §6).
/// <para>
/// The <c>Mark…</c> methods change the order <b>inside the caller's database transaction</b>: Trips begins a
/// transaction on its own connection, saves the trip, passes the transaction here, and commits or rolls back both
/// together. So a trip and its order never get out of step. They don't throw for expected failures; check
/// <see cref="OrderTripResult.Succeeded"/> and roll back when it is false.
/// </para>
/// </summary>
public interface IOrdersForTrips
{
    /// <summary>
    /// Accepted and paid orders not yet scheduled, earliest pickup first ("Create trip → choose order"). A trip still in
    /// <c>draft</c> doesn't schedule its order, so Trips leaves out the orders it already holds a draft for.
    /// </summary>
    Task<IReadOnlyList<TripReadyOrder>> GetTripReadyOrdersAsync(CancellationToken cancellationToken = default);

    /// <summary>One order by number if it is accepted, paid and not yet scheduled, otherwise null.</summary>
    Task<TripReadyOrder?> GetTripReadyOrderAsync(string orderNumber, CancellationToken cancellationToken = default);

    /// <summary>
    /// The order facts a trip page shows (customer contact, payment, fare), whatever the order's status; null if the
    /// order doesn't exist.
    /// </summary>
    Task<TripOrderFacts?> GetOrderFactsAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>A trip was created for the order with a full assignment: the order becomes <c>trip-scheduled</c>.</summary>
    Task<OrderTripResult> MarkTripScheduledAsync(
        Guid orderId, Guid tripId, string tripNumber, Guid coordinatorUserId,
        DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>The driver started the trip: the order becomes <c>in-progress</c>.</summary>
    Task<OrderTripResult> MarkInProgressAsync(
        Guid orderId, Guid driverUserId, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// The trip was completed (by the driver, or by the coordinator for them): the order becomes <c>completed</c>.
    /// <paramref name="actorUserId"/> is whoever completed it.
    /// </summary>
    Task<OrderTripResult> MarkCompletedAsync(
        Guid orderId, Guid actorUserId, DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// The coordinator cancelled the trip: the order becomes <c>cancelled</c>. A paid order keeps <c>paid</c> until the
    /// refund process exists (<see cref="OrderTripResult.AwaitsRefund"/>).
    /// </summary>
    Task<OrderTripResult> MarkCancelledAsync(
        Guid orderId, string reason, Guid coordinatorUserId,
        DbTransaction transaction, CancellationToken cancellationToken = default);
}

/// <summary>
/// An order ready for a trip, with what the trip copies from it. <see cref="CustomerUserId"/> is the customer contact
/// who placed the order: Trips tells them when the trip is scheduled.
/// </summary>
public sealed record TripReadyOrder(
    Guid OrderId,
    string OrderNumber,
    Guid CustomerUserId,
    string CustomerName,
    OrderStop Pickup,
    OrderStop Destination,
    DateTimeOffset PickupAt,
    DateTimeOffset? DeliverBy,
    OrderCargo Cargo,
    int? DistanceKm,
    VehicleType VehicleType,
    decimal QuotedTotal,
    Guid? ReviewedByUserId);

/// <summary>
/// An order as a trip page shows it. <see cref="Status"/> and <see cref="PaymentStatus"/> are the Orders API values
/// (<c>trip-scheduled</c>, <c>paid</c>…). <see cref="QuotedTotal"/> is the current quotation's total, if any.
/// </summary>
public sealed record TripOrderFacts(
    Guid OrderId,
    string OrderNumber,
    Guid CustomerUserId,
    string CompanyName,
    string ContactName,
    string? ContactPhone,
    string ContactEmail,
    string Status,
    string PaymentStatus,
    decimal? QuotedTotal);

/// <summary>A pickup or destination. No coordinates: FleetSync has no GPS or maps.</summary>
public sealed record OrderStop(string Address, string City, string? ContactName, string? ContactPhone);

/// <summary>The cargo. <see cref="Type"/> is the API value: <c>pallets</c>, <c>bags</c>, <c>cartons</c> or <c>loose-items</c>.</summary>
public sealed record OrderCargo(
    string Type,
    string Description,
    decimal WeightKg,
    int UnitsCount,
    string? UnitsDetail,
    string? Handling,
    string? Note);

/// <summary>What happened to an order change. On failure <see cref="ErrorCode"/> is one of <see cref="OrderErrorCodes"/>.</summary>
public sealed record OrderTripResult(bool Succeeded, string? ErrorCode, bool AwaitsRefund = false)
{
    public static OrderTripResult Success(bool awaitsRefund = false) => new(true, null, awaitsRefund);

    public static OrderTripResult Failed(string errorCode) => new(false, errorCode);
}

/// <summary>The Orders module's error codes a caller may receive.</summary>
public static class OrderErrorCodes
{
    public const string NotFound = "orders.not_found";

    /// <summary>The order's status doesn't allow the change (e.g. not paid yet, already cancelled).</summary>
    public const string InvalidTransition = "orders.invalid_transition";

    /// <summary>Someone changed the order at the same moment; roll back and try again.</summary>
    public const string ConcurrentChange = "orders.concurrent_change";

    /// <summary>The order doesn't wait for a payment any more (already paid, cancelled…); see IOrdersForPayments.</summary>
    public const string NotPayable = "orders.not_payable";
}
