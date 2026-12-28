namespace FleetSync.Modules.Orders.Contracts;

/// <summary>
/// Something that happened to an order, published in-process after the change is committed, like the trip events. A
/// module reacts by registering an <see cref="IOrderEventHandler{TEvent}"/> (scoped). A handler that fails is logged
/// and never undoes the order.
/// </summary>
public interface IOrderEvent
{
    Guid OrderId { get; }

    string OrderNumber { get; }

    DateTimeOffset OccurredAt { get; }
}

/// <summary>Reacts to one kind of order event. Register it as a scoped service in the reacting module.</summary>
public interface IOrderEventHandler<in TEvent>
    where TEvent : IOrderEvent
{
    Task HandleAsync(TEvent orderEvent, CancellationToken cancellationToken);
}

/// <summary>
/// The order's status changed through the Orders module itself: placed (<see cref="PreviousStatus"/> null), quoted,
/// accepted, declined, quotation expired. Statuses are the Orders API's kebab-case values.
/// <para>
/// Changes made together with a trip (trip-scheduled, in-progress, completed, cancelled with its trip) are saved in the
/// Trips module's transaction and are announced by the trip events (<c>Trips.Contracts</c>) instead, so a module that
/// follows an order end to end listens to both.
/// </para>
/// </summary>
public sealed record OrderStatusChanged(
    Guid OrderId,
    string OrderNumber,
    Guid CustomerUserId,
    string? PreviousStatus,
    string Status,
    DateTimeOffset OccurredAt) : IOrderEvent;
