using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FluentValidation;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>
/// The tabs of the customer's My orders page; also the <c>?tab=</c> value. Same ids and statuses as the web's
/// myOrdersTabs.ts: "in-progress" covers accepted, trip-scheduled and in-progress orders.
/// </summary>
internal static class CustomerOrderTabs
{
    public const string All = "all";
    public const string PendingReview = "pending-review";
    public const string Quoted = "quoted";
    public const string InProgress = "in-progress";
    public const string Completed = "completed";
    public const string Declined = "declined";

    public static readonly IReadOnlyList<string> Ids = [All, PendingReview, Quoted, InProgress, Completed, Declined];

    /// <summary>The statuses each tab lists; null for All (any status).</summary>
    public static IReadOnlyList<OrderStatus>? Statuses(string tab) => tab switch
    {
        PendingReview => [OrderStatus.PendingReview],
        Quoted => [OrderStatus.Quoted],
        InProgress => [OrderStatus.Accepted, OrderStatus.TripScheduled, OrderStatus.InProgress],
        Completed => [OrderStatus.Completed],
        Declined => [OrderStatus.Declined],
        _ => null,
    };
}

/// <summary>The "placed in" filter; also the <c>?period=</c> value (the web's myOrdersPeriods).</summary>
internal static class CustomerOrderPeriods
{
    public const string Last30Days = "last-30-days";
    public const string Last3Months = "last-3-months";
    public const string Last12Months = "last-12-months";
    public const string AllTime = "all-time";

    public static readonly IReadOnlyList<string> Ids = [Last30Days, Last3Months, Last12Months, AllTime];

    /// <summary>
    /// The first Sri Lankan calendar day the period includes, or null for all time. Same arithmetic as the web mock
    /// (today minus 30 days, 3 months or 12 months); an order counts from the start of that day.
    /// </summary>
    public static DateOnly? FirstDay(string period, DateOnly today) => period switch
    {
        Last30Days => today.AddDays(-30),
        Last3Months => today.AddMonths(-3),
        Last12Months => today.AddYears(-1),
        _ => null,
    };
}

/// <summary>
/// <c>GET /api/customer/orders</c> query string. Search matches the order number or either city. With no tab and no
/// period the list shows every order of the caller's company (the web sends its own defaults).
/// </summary>
internal sealed record CustomerOrderListQuery(string? Tab, string? Search, string? Period, int? Page, int? PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Longest search text accepted (an order number or a city name is far shorter).</summary>
    public const int MaxSearchLength = 100;

    public string TabOrDefault => string.IsNullOrWhiteSpace(Tab) ? CustomerOrderTabs.All : Tab;

    public string PeriodOrDefault => string.IsNullOrWhiteSpace(Period) ? CustomerOrderPeriods.AllTime : Period;

    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? DefaultPageSize;
}

internal sealed class CustomerOrderListQueryValidator : AbstractValidator<CustomerOrderListQuery>
{
    public CustomerOrderListQueryValidator()
    {
        RuleFor(q => q.TabOrDefault)
            .Must(tab => CustomerOrderTabs.Ids.Contains(tab))
            .WithMessage($"Use one of: {string.Join(", ", CustomerOrderTabs.Ids)}.")
            .OverridePropertyName(nameof(CustomerOrderListQuery.Tab));

        RuleFor(q => q.PeriodOrDefault)
            .Must(period => CustomerOrderPeriods.Ids.Contains(period))
            .WithMessage($"Use one of: {string.Join(", ", CustomerOrderPeriods.Ids)}.")
            .OverridePropertyName(nameof(CustomerOrderListQuery.Period));

        RuleFor(q => q.Search).MaximumLength(CustomerOrderListQuery.MaxSearchLength);
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, CustomerOrderListQuery.MaxPageSize);
    }
}

/// <summary>
/// One row of My orders, as raw values (the web formats dates and labels in Sri Lankan time).
/// <see cref="CargoType"/> is what is carried ("Ceramic tiles"); <see cref="Packing"/> how it is packed.
/// <see cref="Amount"/> is the current quotation's total, or null until the order is quoted.
/// </summary>
internal sealed record CustomerOrderListItem(
    string OrderNumber,
    DateTimeOffset CreatedAt,
    string PickupCity,
    string DestinationCity,
    DateTimeOffset PickupAt,
    string CargoType,
    CargoType Packing,
    decimal WeightKg,
    int UnitsCount,
    OrderStatus Status,
    OrderPaymentStatus PaymentStatus,
    decimal? Amount);

/// <summary>One page of the active tab, plus how many orders each tab holds for the same search and period.</summary>
internal sealed record CustomerOrderListResponse(
    IReadOnlyList<CustomerOrderListItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyDictionary<string, int> TabCounts);
