namespace FleetSync.Modules.Trips.Application.Common;

/// <summary>Times are stored in UTC; calendar days are Sri Lankan (same as the Orders module).</summary>
internal static class LocalTime
{
    /// <summary>Asia/Colombo (UTC+05:30, no daylight saving).</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    /// <summary>The Sri Lankan calendar day of an instant.</summary>
    public static DateOnly DayOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>A Sri Lankan date and wall-clock time, as a UTC instant.</summary>
    public static DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>Monday 00:00 of the Sri Lankan week holding <paramref name="instant"/>, as UTC.</summary>
    public static DateTimeOffset WeekStart(DateTimeOffset instant)
    {
        var day = DayOf(instant);
        var sinceMonday = ((int)day.DayOfWeek + 6) % 7;
        return At(day.AddDays(-sinceMonday), TimeOnly.MinValue);
    }
}
