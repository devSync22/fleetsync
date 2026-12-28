namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// A note the driver adds during a trip (TRIP_NOTE in data-model.md; driver plan §4), seen by the coordinator. Created
/// only through <see cref="Add"/>, never edited: a correction is a new note. Its own row, so adding one doesn't touch
/// the trip row (and can't clash with a step saved at the same moment).
/// </summary>
internal sealed class TripNote
{
    public const int MaxLength = 500;

    private TripNote()
    {
    }

    public Guid Id { get; private set; }

    public Guid TripId { get; private set; }

    public string Text { get; private set; } = string.Empty;

    /// <summary>The driver who wrote it (DRIVER Writes TRIP_NOTE).</summary>
    public Guid CreatedByUserId { get; private set; }

    /// <summary>Server time; the phone's clock isn't trusted (plan §4).</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The trip's driver adds a note while the trip is in progress.</summary>
    public static TripNote Add(Trip trip, Guid driverUserId, string text, DateTimeOffset now)
    {
        if (trip.Status != TripStatus.InProgress)
        {
            throw new TripRuleException(TripErrorCodes.InvalidStep, trip.TripNumber, trip.Status,
                $"{trip.TripNumber} is {trip.Status}, so notes can't be added.");
        }

        if (driverUserId != trip.DriverUserId)
        {
            throw new InvalidOperationException($"{trip.TripNumber} isn't assigned to this driver.");
        }

        var trimmed = text.Trim();
        if (trimmed.Length is 0 or > MaxLength)
        {
            throw new ArgumentException($"A note has 1–{MaxLength} characters.", nameof(text));
        }

        return new TripNote
        {
            Id = Guid.CreateVersion7(now),
            TripId = trip.Id,
            Text = trimmed,
            CreatedByUserId = driverUserId,
            CreatedAt = now,
        };
    }
}
