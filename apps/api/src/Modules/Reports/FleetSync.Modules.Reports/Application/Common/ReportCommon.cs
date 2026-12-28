using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace FleetSync.Modules.Reports.Application.Common;

/// <summary>Times are stored in UTC; calendar days are Sri Lankan (same as the Orders and Trips modules).</summary>
internal static class LocalTime
{
    /// <summary>Asia/Colombo (UTC+05:30, no daylight saving).</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");

    /// <summary>The Sri Lankan calendar day of an instant.</summary>
    public static DateOnly DayOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>Midnight at the start of a Sri Lankan day, as a UTC instant.</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    /// <summary>"10:32" in Sri Lanka time.</summary>
    public static string TimeOf(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, Zone).ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>An expected failure, returned instead of thrown; the endpoint sends <see cref="Code"/> as "errorCode".</summary>
internal sealed record ReportError(string Code, int StatusCode, string Title, string Detail);

/// <summary>Success with a <typeparamref name="T"/>, or a <see cref="ReportError"/>.</summary>
internal readonly struct Result<T>
{
    private Result(T? value, ReportError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public ReportError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(ReportError error) => new(default, error);
}

/// <summary>Every error the report endpoints return (reports-plan.md §3).</summary>
internal static class ReportErrors
{
    public static ReportError UnknownType(string type) => new(
        "reports.unknown_type",
        StatusCodes.Status404NotFound,
        "Report not found",
        $"There is no \"{type}\" report. Use trip-summary, vehicle-utilisation, driver-activity or orders-payments.");

    public static ReportError ExportNotFound(Guid id) => new(
        "reports.export_not_found",
        StatusCodes.Status404NotFound,
        "Export not found",
        $"No exported report with id {id} exists.");
}

/// <summary>How numbers are written in reports: "21,480", "21,480 km", "LKR 5.84M", "68%".</summary>
internal static class ReportText
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string Count(decimal value) => value.ToString("#,0", Culture);

    public static string Km(decimal value) => $"{Count(value)} km";

    /// <summary>One decimal, without a trailing ".0": 5.6, 6.</summary>
    public static string OneDecimal(decimal value) => Math.Round(value, 1).ToString("#,0.#", Culture);

    public static string Lkr(decimal value) => value.ToString("#,0", Culture);

    /// <summary>A headline amount: "LKR 5.84M", "LKR 412K", "LKR 950".</summary>
    public static string LkrShort(decimal value) => value switch
    {
        >= 1_000_000m => $"LKR {(value / 1_000_000m).ToString("0.##", Culture)}M",
        >= 10_000m => $"LKR {(value / 1_000m).ToString("0", Culture)}K",
        _ => $"LKR {Count(value)}",
    };

    /// <summary>A share: "68%", "&lt;1%" for a small non-zero share, "0%".</summary>
    public static string Percent(decimal part, decimal whole)
    {
        if (whole <= 0 || part <= 0)
        {
            return "0%";
        }

        var percent = part / whole * 100m;
        return percent < 1m ? "<1%" : $"{Math.Round(percent, 0, MidpointRounding.AwayFromZero).ToString("0", Culture)}%";
    }

    public static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{Count(count)} {many}";

    /// <summary>A duration for "Median 2 h 10 min to quote".</summary>
    public static string Duration(TimeSpan span) => span switch
    {
        { TotalMinutes: < 60 } => $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} min",
        { TotalHours: < 48 } => span.Minutes == 0 ? $"{(int)span.TotalHours} h" : $"{(int)span.TotalHours} h {span.Minutes} min",
        _ => $"{Math.Round(span.TotalDays, 1).ToString("0.#", Culture)} days",
    };
}
