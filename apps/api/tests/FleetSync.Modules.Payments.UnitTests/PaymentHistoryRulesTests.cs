using FleetSync.Modules.Payments.Application.CustomerPayments;
using FleetSync.Modules.Payments.Domain;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>Payment history filters and KPI bounds, in Sri Lankan dates (plan §4.4). Every date here is fixed.</summary>
public class PaymentHistoryRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public void Periods_start_at_Sri_Lankan_midnight()
    {
        // Sri Lanka is UTC+05:30: local midnight is 18:30 UTC the day before.
        Assert.Equal(new DateTimeOffset(2026, 9, 22, 18, 30, 0, TimeSpan.Zero), PaymentHistoryPeriods.From("last-3-months", Today));
        Assert.Equal(new DateTimeOffset(2026, 6, 22, 18, 30, 0, TimeSpan.Zero), PaymentHistoryPeriods.From("last-6-months", Today));
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 18, 30, 0, TimeSpan.Zero), PaymentHistoryPeriods.From("this-year", Today));
    }

    [Fact]
    public void Kpi_month_and_year_are_the_Sri_Lankan_calendar()
    {
        var (month, year) = PaymentHistoryPeriods.KpiBounds(Today);

        Assert.Equal(new DateTimeOffset(2026, 11, 30, 18, 30, 0, TimeSpan.Zero), month);
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 18, 30, 0, TimeSpan.Zero), year);
    }

    [Fact]
    public void Status_filters_never_list_pending_cancelled_or_expired_attempts()
    {
        var all = PaymentHistoryStatuses.Statuses("all");

        Assert.Equal([PaymentStatus.Succeeded, PaymentStatus.Failed, PaymentStatus.Refunded], all);
        Assert.DoesNotContain(PaymentStatus.Pending, all);
        Assert.Equal([PaymentStatus.Succeeded], PaymentHistoryStatuses.Statuses("paid"));
        Assert.Equal([PaymentStatus.Failed], PaymentHistoryStatuses.Statuses("failed"));
    }

    [Theory]
    [InlineData("Succeeded", "paid")]
    [InlineData("Failed", "failed")]
    [InlineData("Refunded", "refunded")]
    public void Rows_show_the_historys_status_names(string status, string shown)
    {
        Assert.Equal(shown, PaymentHistoryStatuses.Of(Enum.Parse<PaymentStatus>(status)));
    }

    [Theory]
    [InlineData(null, null, null, null, true)]
    [InlineData("paid", "this-year", 2, 50, true)]
    [InlineData("pending", null, null, null, false)]
    [InlineData(null, "last-30-days", null, null, false)]
    [InlineData(null, null, 0, null, false)]
    [InlineData(null, null, null, 101, false)]
    public void The_query_is_validated(string? status, string? period, int? page, int? pageSize, bool valid)
    {
        var result = new PaymentHistoryQueryValidator().Validate(new PaymentHistoryQuery(status, period, page, pageSize));

        Assert.Equal(valid, result.IsValid);
    }
}
