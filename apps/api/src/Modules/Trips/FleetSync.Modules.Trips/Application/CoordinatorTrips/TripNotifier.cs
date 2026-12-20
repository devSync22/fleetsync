using System.Globalization;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// After a coordinator change is committed: tells the people involved (driver and mechanic in-app + push, customer
/// in-app + email) and publishes the trip event for other modules (trips-availability-plan.md §7). Never throws: the
/// change is already saved, so a notification problem is logged and the coordinator still gets their response.
/// </summary>
internal sealed partial class TripNotifier(
    INotificationSender notifications,
    IStaffDirectory staff,
    TripEventPublisher events,
    ILogger<TripNotifier> logger)
{
    private const NotificationChannels Staff = NotificationChannels.InApp | NotificationChannels.Push;
    private const NotificationChannels Customer = NotificationChannels.InApp | NotificationChannels.Email;

    /// <summary>A trip got its first vehicle, driver and mechanic (created assigned, or a draft assigned).</summary>
    public async Task<IReadOnlyList<NotifiedResponse>> NotifyAssignedAsync(
        Trip trip, Guid customerUserId, Assignment assignment, CancellationToken cancellationToken)
    {
        var when = Format(trip.PlannedStart);
        var route = TripQueryService.Route(trip);

        await SendAsync(trip, [assignment.Driver.UserId, assignment.Mechanic.UserId], NotificationType.TripAssigned,
            $"New trip assigned · {trip.TripNumber}",
            $"{route} · {when} · Vehicle {assignment.Vehicle.Plate}. Open the trip for the details.",
            Staff, cancellationToken);
        await SendAsync(trip, [customerUserId], NotificationType.TripAssigned,
            $"Your trip is scheduled · {trip.OrderNumber}",
            $"{trip.TripNumber} will collect your cargo on {when} with vehicle {assignment.Vehicle.Plate} ({route}).",
            Customer, cancellationToken);

        await events.PublishAsync(
            new TripAssigned(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber,
                assignment.Vehicle.Id, assignment.Driver.UserId, assignment.Mechanic.UserId, CoordinatorOf(trip),
                trip.PlannedStart, trip.UpdatedAt),
            cancellationToken);

        return
        [
            new(assignment.Driver.UserId, assignment.Driver.FullName, "driver"),
            new(assignment.Mechanic.UserId, assignment.Mechanic.FullName, "mechanic"),
            new(customerUserId, await NameAsync(customerUserId, trip.CustomerName, trip, cancellationToken), "customer"),
        ];
    }

    /// <summary>
    /// An assigned trip was reassigned (and maybe rescheduled). The current driver and mechanic get the new details;
    /// a driver or mechanic who was taken off the trip is told so. The customer isn't told: their pickup time is the
    /// order's, and a changed window is shown on the order page.
    /// </summary>
    public async Task<IReadOnlyList<NotifiedResponse>> NotifyReassignedAsync(
        Trip trip, Assignment assignment, Guid? previousDriver, Guid? previousMechanic, Guid coordinatorUserId,
        string? reason, CancellationToken cancellationToken)
    {
        var notified = new List<NotifiedResponse>
        {
            new(assignment.Driver.UserId, assignment.Driver.FullName, "driver"),
            new(assignment.Mechanic.UserId, assignment.Mechanic.FullName, "mechanic"),
        };

        await SendAsync(trip, [assignment.Driver.UserId, assignment.Mechanic.UserId], NotificationType.TripUpdated,
            $"Trip updated · {trip.TripNumber}",
            $"{TripQueryService.Route(trip)} · {Format(trip.PlannedStart)} · Vehicle {assignment.Vehicle.Plate}. Check the trip for the changes.",
            Staff, cancellationToken);

        var removed = new[] { (Id: previousDriver, Role: "driver"), (Id: previousMechanic, Role: "mechanic") }
            .Where(p => p.Id is { } id && id != assignment.Driver.UserId && id != assignment.Mechanic.UserId)
            .Select(p => (Id: p.Id!.Value, p.Role))
            .ToList();
        if (removed.Count > 0)
        {
            await SendAsync(trip, removed.Select(p => p.Id).ToList(), NotificationType.TripUpdated,
                $"Removed from trip · {trip.TripNumber}",
                $"You're no longer on {trip.TripNumber} ({TripQueryService.Route(trip)}). Your coordinator has reassigned it.",
                Staff, cancellationToken);
            foreach (var (id, role) in removed)
            {
                notified.Add(new(id, await NameAsync(id, TripQueryService.UnknownPerson, trip, cancellationToken), role));
            }
        }

        await events.PublishAsync(
            new TripUpdated(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber,
                assignment.Vehicle.Id, assignment.Driver.UserId, assignment.Mechanic.UserId, coordinatorUserId,
                previousDriver, previousMechanic, trip.PlannedStart, reason, trip.UpdatedAt),
            cancellationToken);

        return notified;
    }

    /// <summary>The trip and its order were cancelled. A paid order gets the "refund to follow" wording.</summary>
    public async Task<IReadOnlyList<NotifiedResponse>> NotifyCancelledAsync(
        Trip trip, Guid? customerUserId, bool awaitsRefund, decimal? refundAmount, CancellationToken cancellationToken)
    {
        var notified = new List<NotifiedResponse>();
        var staffIds = new[] { trip.DriverUserId, trip.MechanicUserId }.OfType<Guid>().ToList();
        if (staffIds.Count > 0)
        {
            await SendAsync(trip, staffIds, NotificationType.TripCancelled,
                $"Trip cancelled · {trip.TripNumber}",
                $"{trip.CancellationReason} Stop the trip and contact your coordinator for next steps.",
                Staff, cancellationToken);
            if (trip.DriverUserId is { } driver)
            {
                notified.Add(new(driver, await NameAsync(driver, TripQueryService.UnknownPerson, trip, cancellationToken), "driver"));
            }

            if (trip.MechanicUserId is { } mechanic)
            {
                notified.Add(new(mechanic, await NameAsync(mechanic, TripQueryService.UnknownPerson, trip, cancellationToken), "mechanic"));
            }
        }

        if (customerUserId is { } customer)
        {
            var refund = awaitsRefund
                ? refundAmount is { } amount
                    ? $" Your card payment of LKR {amount.ToString("N2", CultureInfo.InvariantCulture)} will be refunded in full."
                    : " Your card payment will be refunded in full."
                : "";
            await SendAsync(trip, [customer], NotificationType.TripCancelled,
                $"Trip cancelled · {trip.OrderNumber}",
                $"Your trip {trip.TripNumber} ({TripQueryService.Route(trip)}) was cancelled: {trip.CancellationReason}{refund}",
                Customer, cancellationToken);
            notified.Add(new(customer, await NameAsync(customer, trip.CustomerName, trip, cancellationToken), "customer"));
        }

        await events.PublishAsync(
            new TripCancelled(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, trip.DriverUserId,
                trip.MechanicUserId, trip.CancelledByUserId ?? Guid.Empty, trip.CancellationReason ?? "", awaitsRefund,
                trip.CancelledAt ?? trip.UpdatedAt),
            cancellationToken);

        return notified;
    }

    /// <summary>
    /// The coordinator closed the trip for the driver (KAN-294). The driver is told why; <see cref="TripCompleted"/> is
    /// published exactly as for the driver's own step, so its handlers (e.g. the completion email) run the same way.
    /// </summary>
    public async Task NotifyMarkedCompletedAsync(Trip trip, Guid coordinatorUserId, CancellationToken cancellationToken)
    {
        if (trip.DriverUserId is { } driver)
        {
            var coordinator = await NameAsync(coordinatorUserId, "Your coordinator", trip, cancellationToken);
            await SendAsync(trip, [driver], NotificationType.TripUpdated,
                $"Trip completed · {trip.TripNumber}",
                $"{coordinator} marked {trip.TripNumber} completed at " +
                $"{(trip.EndOdometerKm ?? 0).ToString("N0", CultureInfo.InvariantCulture)} km: {trip.CompletionReason}",
                Staff, cancellationToken);

            await events.PublishAsync(
                new TripCompleted(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, driver, trip.MechanicUserId,
                    trip.CompletedAt!.Value),
                cancellationToken);
        }
    }

    /// <summary>"12 Dec, 08:30" in Sri Lankan time.</summary>
    internal static string Format(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, LocalTime.Zone).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The coordinator of the latest assignment, or whoever created the trip. Also the chat room's coordinator
    /// (<c>ITripsForChat</c>). Needs the assignments loaded.
    /// </summary>
    internal static Guid CoordinatorOf(Trip trip) =>
        trip.Assignments.MaxBy(a => a.AssignedAt)?.AssignedByUserId ?? trip.CreatedByUserId;

    private async Task SendAsync(
        Trip trip, IReadOnlyList<Guid> recipients, NotificationType type, string title, string body,
        NotificationChannels channels, CancellationToken cancellationToken)
    {
        try
        {
            await notifications.SendAsync(
                new NotificationRequest(recipients, type, title, body,
                    new NotificationData(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber), channels),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogNotificationFailed(exception, type, trip.TripNumber);
        }
    }

    /// <summary>The account's name, or <paramref name="fallback"/> when it can't be read.</summary>
    private async Task<string> NameAsync(Guid userId, string fallback, Trip trip, CancellationToken cancellationToken)
    {
        try
        {
            var users = await staff.FindUsersAsync([userId], cancellationToken);
            return users.FirstOrDefault()?.FullName ?? fallback;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogNotificationFailed(exception, NotificationType.TripUpdated, trip.TripNumber);
            return fallback;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not send the {Type} notification for {TripNumber}; the trip is saved.")]
    private partial void LogNotificationFailed(Exception exception, NotificationType type, string tripNumber);
}
