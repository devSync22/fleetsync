namespace FleetSync.Modules.Orders.Application.Common;

/// <summary>
/// PostgreSQL <c>timestamptz</c> keeps whole microseconds, while .NET times carry 100-ns ticks. A time saved from
/// memory would come back from the database slightly different, so a response built right after saving (e.g.
/// <c>respondedAt</c>) wouldn't match the same value read later. Truncate "now" with this before it reaches the domain.
/// </summary>
internal static class StoredTime
{
    /// <summary>The time cut to whole microseconds, exactly as PostgreSQL stores it.</summary>
    public static DateTimeOffset Truncate(DateTimeOffset value) =>
        new(value.Ticks - value.Ticks % 10, value.Offset);

    /// <summary>The clock's current time, cut to what PostgreSQL stores.</summary>
    public static DateTimeOffset Now(TimeProvider clock) => Truncate(clock.GetUtcNow());
}
