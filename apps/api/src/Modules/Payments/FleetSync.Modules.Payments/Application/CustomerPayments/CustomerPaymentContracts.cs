using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FluentValidation;

namespace FleetSync.Modules.Payments.Application.CustomerPayments;

/// <summary><c>GET /api/customer/payments/{paymentNumber}</c>: the result page (plan §4.3).</summary>
internal sealed record PaymentStatusResponse(
    string PaymentNumber,
    string OrderNumber,
    PaymentStatus Status,
    decimal Amount,
    string Currency,
    string? Method,
    string? CardLast4,
    string? Reference,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? QuotationValidUntil,
    string? InvoiceNumber);

/// <summary>One row of Payment history (plan §4.4). <see cref="Status"/> is the history's value: paid, failed, refunded.</summary>
internal sealed record PaymentHistoryItem(
    string PaymentNumber,
    string OrderNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string PickupCity,
    string DestinationCity,
    decimal Amount,
    string Status,
    string? Reference,
    string? FailureReason,
    string? InvoiceNumber);

internal sealed record AmountAndCount(decimal Amount, int Count);

internal sealed record LastPayment(decimal Amount, string OrderNumber, DateTimeOffset PaidAt);

internal sealed record AmountAndOrders(decimal Amount, int OrderCount);

/// <summary>Over all of the company's payments whatever the filters; month and year in Sri Lankan time.</summary>
internal sealed record PaymentKpis(
    AmountAndCount PaidThisMonth,
    LastPayment? LastPayment,
    int FailedThisMonth,
    AmountAndOrders PaidThisYear);

internal sealed record PaymentHistoryResponse(
    IReadOnlyList<PaymentHistoryItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    PaymentKpis Kpis);

/// <summary>The history's status filter (the web's filters).</summary>
internal static class PaymentHistoryStatuses
{
    public const string All = "all";
    public const string Paid = "paid";
    public const string Failed = "failed";
    public const string Refunded = "refunded";

    public static readonly IReadOnlyList<string> Ids = [All, Paid, Failed, Refunded];

    /// <summary>The attempt statuses a filter lists. Pending, cancelled and expired attempts are never listed.</summary>
    public static IReadOnlyList<PaymentStatus> Statuses(string filter) => filter switch
    {
        Paid => [PaymentStatus.Succeeded],
        Failed => [PaymentStatus.Failed],
        Refunded => [PaymentStatus.Refunded],
        _ => [PaymentStatus.Succeeded, PaymentStatus.Failed, PaymentStatus.Refunded],
    };

    /// <summary>The value a row shows.</summary>
    public static string Of(PaymentStatus status) => status switch
    {
        PaymentStatus.Succeeded => Paid,
        PaymentStatus.Refunded => Refunded,
        _ => Failed,
    };
}

/// <summary>The history's period filter, in Sri Lankan dates.</summary>
internal static class PaymentHistoryPeriods
{
    public const string Last3Months = "last-3-months";
    public const string Last6Months = "last-6-months";
    public const string ThisYear = "this-year";

    public static readonly IReadOnlyList<string> Ids = [Last3Months, Last6Months, ThisYear];

    /// <summary>The first instant the period includes (start of that Sri Lankan day).</summary>
    public static DateTimeOffset From(string period, DateOnly today) => LocalTime.StartOf(period switch
    {
        Last6Months => today.AddMonths(-6),
        ThisYear => new DateOnly(today.Year, 1, 1),
        _ => today.AddMonths(-3),
    });

    /// <summary>The UTC instants where the Sri Lankan month and year containing <paramref name="today"/> start.</summary>
    public static (DateTimeOffset MonthStart, DateTimeOffset YearStart) KpiBounds(DateOnly today) =>
        (LocalTime.StartOf(new DateOnly(today.Year, today.Month, 1)), LocalTime.StartOf(new DateOnly(today.Year, 1, 1)));
}

/// <summary><c>GET /api/customer/payments</c> query string. Defaults: all, last 3 months, page 1, 20 per page.</summary>
internal sealed record PaymentHistoryQuery(string? Status, string? Period, int? Page, int? PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public string StatusOrDefault => string.IsNullOrWhiteSpace(Status) ? PaymentHistoryStatuses.All : Status;

    public string PeriodOrDefault => string.IsNullOrWhiteSpace(Period) ? PaymentHistoryPeriods.Last3Months : Period;

    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? DefaultPageSize;
}

internal sealed class PaymentHistoryQueryValidator : AbstractValidator<PaymentHistoryQuery>
{
    public PaymentHistoryQueryValidator()
    {
        RuleFor(q => q.StatusOrDefault)
            .Must(s => PaymentHistoryStatuses.Ids.Contains(s))
            .WithMessage($"Use one of: {string.Join(", ", PaymentHistoryStatuses.Ids)}.")
            .OverridePropertyName(nameof(PaymentHistoryQuery.Status));
        RuleFor(q => q.PeriodOrDefault)
            .Must(p => PaymentHistoryPeriods.Ids.Contains(p))
            .WithMessage($"Use one of: {string.Join(", ", PaymentHistoryPeriods.Ids)}.")
            .OverridePropertyName(nameof(PaymentHistoryQuery.Period));
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, PaymentHistoryQuery.MaxPageSize);
    }
}

/// <summary>What the result page and history show for an attempt.</summary>
internal static class PaymentViews
{
    public const string CancelledReason = "You cancelled the payment.";

    /// <summary>PayHere's message for a failed attempt, a fixed text for a cancelled one, otherwise null.</summary>
    public static string? FailureReason(PaymentStatus status, string? statusMessage) => status switch
    {
        PaymentStatus.Failed => statusMessage ?? "The payment was declined.",
        PaymentStatus.Cancelled => CancelledReason,
        _ => null,
    };
}
