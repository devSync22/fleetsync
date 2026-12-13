namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// One entry of a trip's history (TRIP_EVENT, DI-38), written by <see cref="Trip"/> on every change and never edited,
/// like ORDER_EVENT in the Orders module (DI-30).
/// </summary>
internal sealed class TripEvent
{
    private TripEvent()
    {
    }

    public Guid Id { get; private set; }

    public Guid TripId { get; private set; }

    public TripEventType Type { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Who did it; null for the system.</summary>
    public Guid? ActorUserId { get; private set; }

    /// <summary>A reason, the new times, an odometer value… depending on <see cref="Type"/>.</summary>
    public string? Detail { get; private set; }

    internal static TripEvent Create(Guid tripId, TripEventType type, DateTimeOffset now, Guid? actorUserId, string? detail) =>
        new()
        {
            Id = Guid.CreateVersion7(now),
            TripId = tripId,
            Type = type,
            OccurredAt = now,
            ActorUserId = actorUserId,
            Detail = detail,
        };
}
