using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Domain;
using FluentValidation;

namespace FleetSync.Modules.Orders.Application.CustomerQuotations;

/// <summary><c>POST /api/customer/orders/{orderNumber}/quotation/decline</c>: why the customer says no.</summary>
internal sealed record DeclineQuotationRequest(string? Reason);

/// <summary>A reason is required (the domain records it for the coordinator), trimmed, at most 500 characters.</summary>
internal sealed class DeclineQuotationRequestValidator : AbstractValidator<DeclineQuotationRequest>
{
    /// <summary>Same as the web's DECLINE_REASON_MAX and the FareQuotations.DeclineReason column.</summary>
    public const int ReasonMax = 500;

    public DeclineQuotationRequestValidator()
    {
        RuleFor(r => r.Reason).Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason)).WithMessage("Tell the coordinator why you are declining.")
            .Must(reason => reason!.Trim().Length <= ReasonMax).WithMessage($"Keep the reason to {ReasonMax} characters.");
    }
}

/// <summary>Who sent the quotation, as the customer sees it.</summary>
internal sealed record QuotationSenderResponse(string Name, string Role);

/// <summary>What was quoted for: the order's stops, times and cargo.</summary>
internal sealed record QuotedOrderResponse(
    LocationResponse Pickup,
    DateTimeOffset PickupAt,
    LocationResponse Destination,
    DateTimeOffset? DeliverBy,
    CustomerCargoResponse Cargo);

/// <summary>
/// The Fare quotation page: the current sent quotation and what it was for. <see cref="Status"/> is the effective
/// status: a sent quotation past its validity is <c>expired</c> even before the expiry job marks it. No view counts.
/// <see cref="SentBy"/> is null when the coordinator's account can't be found.
/// </summary>
internal sealed record CustomerQuotationDetailResponse(
    string OrderNumber,
    string QuotationNumber,
    QuotationStatus Status,
    VehicleType VehicleType,
    IReadOnlyList<QuotationLineResponse> Lines,
    decimal Total,
    DateTimeOffset ValidUntil,
    string? MessageToCustomer,
    DateTimeOffset? SentAt,
    QuotationSenderResponse? SentBy,
    DateTimeOffset? RespondedAt,
    string? DeclineReason,
    OrderStatus OrderStatus,
    OrderPaymentStatus PaymentStatus,
    QuotedOrderResponse Order);

/// <summary>The customer's answer to a quotation.</summary>
internal enum QuotationAnswer
{
    Accept,
    Decline,
}

/// <summary>What answering a quotation leads to, before anything is changed.</summary>
internal enum AnswerOutcome
{
    /// <summary>The quotation is open: apply the answer.</summary>
    Apply,

    /// <summary>The same answer was already given: return the quotation unchanged (200).</summary>
    Unchanged,

    /// <summary>The other answer was already given: 409 orders.quotation_answered.</summary>
    Answered,

    /// <summary>Past its validity, marked or not: 409 orders.quotation_expired.</summary>
    Expired,

    /// <summary>The order isn't waiting for an answer (e.g. cancelled): 409 orders.invalid_transition.</summary>
    NotOpen,
}

/// <summary>The customer-side quotation rules, as pure functions (unit-tested on their own).</summary>
internal static class CustomerQuotationRules
{
    /// <summary>A sent quotation whose validity has passed counts as expired, whether or not the job has run.</summary>
    public static QuotationStatus EffectiveStatus(FareQuotation quotation, DateTimeOffset now) =>
        quotation.Status == QuotationStatus.Sent && quotation.IsExpiredAt(now) ? QuotationStatus.Expired : quotation.Status;

    /// <summary>What <paramref name="answer"/> to the order's current quotation leads to at <paramref name="now"/>.</summary>
    public static AnswerOutcome Decide(TransportOrder order, FareQuotation quotation, QuotationAnswer answer, DateTimeOffset now)
    {
        var given = answer == QuotationAnswer.Accept ? QuotationStatus.Accepted : QuotationStatus.Declined;
        return EffectiveStatus(quotation, now) switch
        {
            var status when status == given => AnswerOutcome.Unchanged,
            QuotationStatus.Accepted or QuotationStatus.Declined => AnswerOutcome.Answered,
            QuotationStatus.Expired => AnswerOutcome.Expired,
            QuotationStatus.Sent when order.Status == OrderStatus.Quoted => AnswerOutcome.Apply,
            _ => AnswerOutcome.NotOpen,
        };
    }

    /// <summary>
    /// Whether opening the quotation counts as a view: only while the customer can still answer it. Every GET counts
    /// (refreshes too); the coordinator sees "Opened N times".
    /// </summary>
    public static bool CountsAsView(TransportOrder order, FareQuotation quotation, DateTimeOffset now) =>
        order.Status == OrderStatus.Quoted && EffectiveStatus(quotation, now) == QuotationStatus.Sent;
}

/// <summary>
/// The tabs of the customer's Quotations page; also the <c>?tab=</c> value (the web's quotationTabs.ts).
/// "awaiting" is a sent quotation still valid; "expired" includes sent ones past their validity.
/// </summary>
internal static class CustomerQuotationTabs
{
    public const string Awaiting = "awaiting";
    public const string Accepted = "accepted";
    public const string Declined = "declined";
    public const string Expired = "expired";
    public const string All = "all";

    public static readonly IReadOnlyList<string> Ids = [Awaiting, Accepted, Declined, Expired, All];

    /// <summary>
    /// The quotations a customer sees: each order's current one (no drafts, no superseded ones).
    /// </summary>
    public static IQueryable<FareQuotation> Answerable(IQueryable<FareQuotation> quotations) =>
        quotations.Where(q => q.Status != QuotationStatus.Draft && q.Status != QuotationStatus.Superseded);

    /// <summary>Filters to one tab, with the effective status at <paramref name="now"/>.</summary>
    public static IQueryable<FareQuotation> InTab(IQueryable<FareQuotation> quotations, string tab, DateTimeOffset now) => tab switch
    {
        Awaiting => quotations.Where(q => q.Status == QuotationStatus.Sent && q.ValidUntil > now),
        Accepted => quotations.Where(q => q.Status == QuotationStatus.Accepted),
        Declined => quotations.Where(q => q.Status == QuotationStatus.Declined),
        Expired => quotations.Where(q => q.Status == QuotationStatus.Expired || (q.Status == QuotationStatus.Sent && q.ValidUntil <= now)),
        _ => quotations,
    };

    /// <summary>The tab a quotation with this stored status (and validity) counts under, besides All.</summary>
    public static string TabOf(QuotationStatus status, bool pastValidity) => status switch
    {
        QuotationStatus.Sent => pastValidity ? Expired : Awaiting,
        QuotationStatus.Accepted => Accepted,
        QuotationStatus.Declined => Declined,
        _ => Expired,
    };
}

/// <summary><c>GET /api/customer/quotations</c> query string. Default tab: awaiting (as on the web).</summary>
internal sealed record CustomerQuotationListQuery(string? Tab, int? Page, int? PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public string TabOrDefault => string.IsNullOrWhiteSpace(Tab) ? CustomerQuotationTabs.Awaiting : Tab;

    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? DefaultPageSize;
}

internal sealed class CustomerQuotationListQueryValidator : AbstractValidator<CustomerQuotationListQuery>
{
    public CustomerQuotationListQueryValidator()
    {
        RuleFor(q => q.TabOrDefault)
            .Must(tab => CustomerQuotationTabs.Ids.Contains(tab))
            .WithMessage($"Use one of: {string.Join(", ", CustomerQuotationTabs.Ids)}.")
            .OverridePropertyName(nameof(CustomerQuotationListQuery.Tab));
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, CustomerQuotationListQuery.MaxPageSize);
    }
}

/// <summary>One row of the Quotations page, as raw values. <see cref="Status"/> is the effective status.</summary>
internal sealed record CustomerQuotationListItem(
    string OrderNumber,
    string QuotationNumber,
    string PickupCity,
    string DestinationCity,
    DateTimeOffset? SentAt,
    DateTimeOffset ValidUntil,
    decimal Total,
    QuotationStatus Status,
    OrderPaymentStatus PaymentStatus);

/// <summary>The awaiting quotation that expires first, for the page's banner.</summary>
internal sealed record SoonestAwaitingResponse(string OrderNumber, DateTimeOffset ValidUntil);

/// <summary>One page of a tab, the tab counts, and the soonest-expiring awaiting quotation (across all pages).</summary>
internal sealed record CustomerQuotationListResponse(
    IReadOnlyList<CustomerQuotationListItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyDictionary<string, int> TabCounts,
    SoonestAwaitingResponse? SoonestAwaiting);
