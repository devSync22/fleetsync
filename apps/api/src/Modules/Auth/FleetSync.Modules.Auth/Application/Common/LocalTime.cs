namespace FleetSync.Modules.Auth.Application.Common;

/// <summary>
/// Times are stored in UTC; the business runs in Sri Lanka. Use this whenever a calendar day matters
/// (licence expiry, "audit events today"). Each module keeps its own copy (modules share no internals).
/// </summary>
internal static class LocalTime
{
    /// <summary>Asia/Colombo (UTC+05:30, no daylight saving).</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    /// <summary>Today's date in Sri Lanka.</summary>
    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone).DateTime);

    /// <summary>The UTC instant where the given Sri Lankan calendar day starts.</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
