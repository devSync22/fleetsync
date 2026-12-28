using System.Globalization;
using FleetSync.Modules.Reports.Application.Common;

namespace FleetSync.Modules.Reports.Application;

/// <summary>
/// A report period: Sri Lankan days <see cref="From"/> to <see cref="To"/>, both included (reports-plan.md §1).
/// <see cref="Today"/> is the day the report is made: days after it are not counted.
/// </summary>
internal sealed record ReportPeriod(DateOnly From, DateOnly To, DateOnly Today)
{
    /// <summary>The longest period a report covers.</summary>
    public const int MaxDays = 366;

    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>Midnight starting <see cref="From"/>, as UTC.</summary>
    public DateTimeOffset Start => LocalTime.StartOf(From);

    /// <summary>Midnight after <see cref="To"/>, as UTC (exclusive).</summary>
    public DateTimeOffset End => LocalTime.StartOf(To.AddDays(1));

    public int TotalDays => To.DayNumber - From.DayNumber + 1;

    /// <summary>The last day counted: <see cref="To"/>, or today when the period hasn't ended yet.</summary>
    public DateOnly LastCountedDay => To < Today ? To : Today;

    /// <summary>Days from <see cref="From"/> to today or <see cref="To"/>; 0 for a period that hasn't started.</summary>
    public int CountedDays => Math.Max(0, LastCountedDay.DayNumber - From.DayNumber + 1);

    public bool Contains(DateTimeOffset? instant) => instant is { } i && i >= Start && i < End;

    /// <summary>
    /// "Dec 2026" for a whole month, "Q4 2026" for a whole quarter, "2026" for a whole year, otherwise
    /// "1 – 17 Dec 2026", "28 Nov – 17 Dec 2026" or "20 Dec 2026 – 5 Jan 2027".
    /// </summary>
    public string Label
    {
        get
        {
            var monthStart = new DateOnly(From.Year, From.Month, 1);
            if (From == monthStart && To == monthStart.AddMonths(1).AddDays(-1))
            {
                return From.ToString("MMM yyyy", Culture);
            }

            if (From.Month % 3 == 1 && From == monthStart && To == monthStart.AddMonths(3).AddDays(-1))
            {
                return $"Q{(From.Month + 2) / 3} {From.Year}";
            }

            if (From == new DateOnly(From.Year, 1, 1) && To == new DateOnly(From.Year, 12, 31))
            {
                return From.Year.ToString(Culture);
            }

            if (From == To)
            {
                return From.ToString("d MMM yyyy", Culture);
            }

            if (From.Year != To.Year)
            {
                return $"{From.ToString("d MMM yyyy", Culture)} – {To.ToString("d MMM yyyy", Culture)}";
            }

            return From.Month == To.Month
                ? $"{From.Day} – {To.ToString("d MMM yyyy", Culture)}"
                : $"{From.ToString("d MMM", Culture)} – {To.ToString("d MMM yyyy", Culture)}";
        }
    }

    /// <summary>
    /// The chart's bars: one per day up to 31 days (labelled "1", "2"… within one month, else "30 Nov"), otherwise
    /// one per week starting Monday (labelled by that Monday, "7 Oct"; the first and last weeks are cut to the period).
    /// </summary>
    public IReadOnlyList<ReportBucket> Buckets()
    {
        if (TotalDays <= 31)
        {
            var oneMonth = From.Year == To.Year && From.Month == To.Month;
            return Enumerable.Range(0, TotalDays)
                .Select(i => From.AddDays(i))
                .Select(day => new ReportBucket(
                    oneMonth ? day.Day.ToString(Culture) : day.ToString("d MMM", Culture), day, day))
                .ToList();
        }

        var buckets = new List<ReportBucket>();
        var weekStart = From.AddDays(-(((int)From.DayOfWeek + 6) % 7));
        while (weekStart <= To)
        {
            var first = weekStart < From ? From : weekStart;
            var last = weekStart.AddDays(6) > To ? To : weekStart.AddDays(6);
            buckets.Add(new ReportBucket(weekStart.ToString("d MMM", Culture), first, last));
            weekStart = weekStart.AddDays(7);
        }

        return buckets;
    }
}

/// <summary>One bar of a report chart: Sri Lankan days <see cref="First"/> to <see cref="Last"/>, both included.</summary>
internal sealed record ReportBucket(string Label, DateOnly First, DateOnly Last)
{
    public bool Contains(DateOnly day) => day >= First && day <= Last;

    public int Days => Last.DayNumber - First.DayNumber + 1;
}
