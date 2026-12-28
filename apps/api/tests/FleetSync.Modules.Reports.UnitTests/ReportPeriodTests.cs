using FleetSync.Modules.Reports.Application;
using FleetSync.Modules.Reports.Application.Common;

namespace FleetSync.Modules.Reports.UnitTests;

public sealed class ReportPeriodTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    private static ReportPeriod Period(string from, string to) => new(DateOnly.Parse(from), DateOnly.Parse(to), Today);

    [Theory]
    [InlineData("2026-12-01", "2026-12-17", "1 – 17 Dec 2026")]
    [InlineData("2026-11-01", "2026-11-30", "Nov 2026")]
    [InlineData("2026-07-01", "2026-09-30", "Q3 2026")]
    [InlineData("2026-01-01", "2026-12-31", "2026")]
    [InlineData("2026-11-28", "2026-12-17", "28 Nov – 17 Dec 2026")]
    [InlineData("2026-12-20", "2027-01-05", "20 Dec 2026 – 5 Jan 2027")]
    [InlineData("2026-12-17", "2026-12-17", "17 Dec 2026")]
    public void Label_ReadsLikeTheDesign(string from, string to, string expected) =>
        Assert.Equal(expected, Period(from, to).Label);

    [Fact]
    public void Window_IsSriLankanMidnightToMidnight()
    {
        var period = Period("2026-12-01", "2026-12-17");

        Assert.Equal(DateTimeOffset.Parse("2026-11-30T18:30:00Z"), period.Start);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T18:30:00Z"), period.End);
        Assert.True(period.Contains(DateTimeOffset.Parse("2026-11-30T18:30:00Z")));
        Assert.False(period.Contains(DateTimeOffset.Parse("2026-12-17T18:30:00Z")));
    }

    [Fact]
    public void CountedDays_StopAtToday()
    {
        Assert.Equal(17, Period("2026-12-01", "2026-12-31").CountedDays);
        Assert.Equal(30, Period("2026-11-01", "2026-11-30").CountedDays);
        Assert.Equal(0, Period("2027-01-01", "2027-01-31").CountedDays);
    }

    [Fact]
    public void Buckets_AreDaysWithinAMonth()
    {
        var buckets = Period("2026-12-01", "2026-12-17").Buckets();

        Assert.Equal(17, buckets.Count);
        Assert.Equal("1", buckets[0].Label);
        Assert.Equal("17", buckets[^1].Label);
    }

    [Fact]
    public void Buckets_NameTheMonth_WhenDaysCrossOne()
    {
        var buckets = Period("2026-11-28", "2026-12-03").Buckets();

        Assert.Equal(["28 Nov", "29 Nov", "30 Nov", "1 Dec", "2 Dec", "3 Dec"], buckets.Select(b => b.Label));
    }

    [Fact]
    public void Buckets_AreWeeksStartingMonday_ForLongPeriods()
    {
        var buckets = Period("2026-07-01", "2026-09-30").Buckets();

        // 1 Jul 2026 is a Wednesday: the first week starts Monday 29 Jun but is cut to the period.
        Assert.Equal("29 Jun", buckets[0].Label);
        Assert.Equal(new DateOnly(2026, 7, 1), buckets[0].First);
        Assert.Equal(new DateOnly(2026, 7, 5), buckets[0].Last);
        Assert.Equal(new DateOnly(2026, 9, 30), buckets[^1].Last);
        Assert.Equal(92, buckets.Sum(b => b.Days));
    }

    [Theory]
    [InlineData(21480, "21,480")]
    [InlineData(0, "0")]
    public void Count_UsesThousandSeparators(int value, string expected) => Assert.Equal(expected, ReportText.Count(value));

    [Theory]
    [InlineData(5_840_000, "LKR 5.84M")]
    [InlineData(412_300, "LKR 412K")]
    [InlineData(950, "LKR 950")]
    public void LkrShort_ShortensBigAmounts(decimal value, string expected) => Assert.Equal(expected, ReportText.LkrShort(value));

    [Theory]
    [InlineData(68, 100, "68%")]
    [InlineData(1, 300, "<1%")]
    [InlineData(0, 0, "0%")]
    public void Percent_RoundsAndFlagsSmallShares(int part, int whole, string expected) =>
        Assert.Equal(expected, ReportText.Percent(part, whole));

    [Theory]
    [InlineData(25, "25 min")]
    [InlineData(130, "2 h 10 min")]
    [InlineData(120, "2 h")]
    [InlineData(60 * 72, "3 days")]
    public void Duration_ReadsNaturally(int minutes, string expected) =>
        Assert.Equal(expected, ReportText.Duration(TimeSpan.FromMinutes(minutes)));
}
