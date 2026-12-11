using System.Globalization;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// After an assigned trip is committed: tells the driver and mechanic (in-app + push) and the customer (in-app + email),
/// then publishes <see cref="TripAssigned"/> for other modules (trips-availability-plan.md §7). Never throws: the trip is
/// already saved, so a notification problem is logged and the coordinator still gets their 201.
/// </summary>
internal sealed partial class TripAssignedNotifier(
    INotificationSender notifications,
    IStaffDirectory staff,
    TripEventPublisher events,
    ILogger<TripAssignedNotifier> logger)
{
    public async Task<IReadOnlyList<NotifiedResponse>> NotifyAsync(
        Trip trip, Guid customerUserId, Assignment assignment, CancellationToken cancellationToken)
    {
        var notified = new List<NotifiedResponse>();
        var data = new NotificationData(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber);
        var when = Format(trip.PlannedStart);
        var route = TripCreationService.Route(trip.Pickup.City, trip.Destination.City);

        await SendAsync(
            new NotificationRequest(
                [assignment.Driver.UserId, assignment.Mechanic.UserId],
                NotificationType.TripAssigned,
                $"New trip assigned · {trip.TripNumber}",
                $"{route} · {when} · Vehicle {assignment.Vehicle.Plate}. Open the trip for the details.",
                data,
                NotificationChannels.InApp | NotificationChannels.Push),
            trip.TripNumber,
            cancellationToken);
        notified.Add(new NotifiedResponse(assignment.Driver.UserId, assignment.Driver.FullName, "driver"));
        notified.Add(new NotifiedResponse(assignment.Mechanic.UserId, assignment.Mechanic.FullName, "mechanic"));

        await SendAsync(
            new NotificationRequest(
                [customerUserId],
                NotificationType.TripAssigned,
                $"Your trip is scheduled · {trip.OrderNumber}",
                $"{trip.TripNumber} will collect your cargo on {when} with vehicle {assignment.Vehicle.Plate} ({route}).",
                data,
                NotificationChannels.InApp | NotificationChannels.Email),
            trip.TripNumber,
            cancellationToken);
        notified.Add(new NotifiedResponse(customerUserId, await CustomerNameAsync(customerUserId, trip, cancellationToken), "customer"));

        await events.PublishAsync(
            new TripAssigned(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber,
                assignment.Vehicle.Id, assignment.Driver.UserId, assignment.Mechanic.UserId, trip.CreatedByUserId,
                trip.PlannedStart, trip.UpdatedAt),
            cancellationToken);

        return notified;
    }

    /// <summary>"12 Dec, 08:30" in Sri Lankan time.</summary>
    internal static string Format(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, LocalTime.Zone).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);

    private async Task SendAsync(NotificationRequest request, string tripNumber, CancellationToken cancellationToken)
    {
        try
        {
            await notifications.SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogNotificationFailed(exception, request.Type, tripNumber);
        }
    }

    /// <summary>The contact person's name, or the company when the account can't be read.</summary>
    private async Task<string> CustomerNameAsync(Guid customerUserId, Trip trip, CancellationToken cancellationToken)
    {
        try
        {
            var users = await staff.FindUsersAsync([customerUserId], cancellationToken);
            return users.FirstOrDefault()?.FullName ?? trip.CustomerName;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogNotificationFailed(exception, NotificationType.TripAssigned, trip.TripNumber);
            return trip.CustomerName;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not send the {Type} notification for {TripNumber}; the trip is saved.")]
    private partial void LogNotificationFailed(Exception exception, NotificationType type, string tripNumber);
}
