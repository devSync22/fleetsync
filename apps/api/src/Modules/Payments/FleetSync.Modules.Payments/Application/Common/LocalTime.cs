namespace FleetSync.Modules.Payments.Application.Common;

/// <summary>
/// Times are stored in UTC; the business runs in Sri Lanka. Used for the payment number's year and the history
/// filters and KPIs (this month, this year).
/// </summary>
internal static class LocalTime
{
    /// <summary>Asia/Colombo (UTC+05:30, no daylight saving).</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    /// <summary>A Sri Lankan date at midnight, as a UTC instant.</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>The Sri Lankan date of an instant.</summary>
    public static DateOnly DateOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>Today's date in Sri Lanka.</summary>
    public static DateOnly Today(TimeProvider clock) => DateOf(clock.GetUtcNow());
}
