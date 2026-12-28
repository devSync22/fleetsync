namespace FleetSync.Modules.Orders.Domain;

// Status and type values agreed in docs/design/orders-module-plan.md §2–§3 (DI-14).
// Stored as strings; sent as kebab-case JSON ("pending-review"), matching both web apps.

/// <summary>Where a transport order is in its life.</summary>
internal enum OrderStatus
{
    PendingReview,
    Quoted,
    Accepted,
    TripScheduled,
    InProgress,
    Completed,
    Declined,
    QuotationExpired,
    Cancelled,
}

/// <summary>
/// The customer's side of the money, as the Orders module shows it. A projection: the Payments module owns the
/// payments themselves and updates this value.
/// </summary>
internal enum OrderPaymentStatus
{
    NotDue,
    AwaitingPayment,
    Paid,
    PaymentFailed,
    Refunded,
    NoPayment,
}

/// <summary>
/// A fare quotation's life. A sent quotation is never edited: re-quoting supersedes it (BR-32).
/// </summary>
internal enum QuotationStatus
{
    Draft,
    Sent,
    Accepted,
    Declined,
    Expired,
    Superseded,
}

/// <summary>How the cargo is packed; decides which units the customer entered (DI-12).</summary>
internal enum CargoType
{
    Pallets,
    Bags,
    Cartons,
    LooseItems,
}

/// <summary>
/// The handling needs a customer ticks on the New order form (DI-12). Stored as text, e.g. "Fragile, KeepUpright";
/// sent as kebab-case ids ("fragile", "keep-upright"), the same ids the web form uses.
/// </summary>
[Flags]
internal enum CargoHandling
{
    None = 0,
    Fragile = 1,
    KeepUpright = 2,
    CoveredTruck = 4,
    ForkliftPickup = 8,
    ForkliftDestination = 16,
    LoadingHelp = 32,
}

// VehicleType (light-5, heavy-9, heavy-14) is the Fleet module's public enum (FleetSync.Modules.Fleet.Contracts),
// imported for the whole module in GlobalUsings.cs, so quotations, trips and vehicles share one set of values.

/// <summary>Something that happened to an order; the history timeline both web apps show (plan §2, DI-30).</summary>
internal enum OrderEventType
{
    Submitted,
    QuotationSent,
    QuotationOpened,
    QuotationAccepted,
    PaymentReceived,
    PaymentFailed,
    QuotationDeclined,
    QuotationExpired,
    TripScheduled,
    TripStarted,
    Delivered,
    Cancelled,

    /// <summary>A paid order was cancelled; the refund waits for the refund process (trips-availability-plan.md §6).</summary>
    RefundPending,
}

/// <summary>What a quotation line charges for. Distance lines are km × the vehicle type's rate.</summary>
internal enum QuotationLineKind
{
    Distance,
    Load,
    Handling,
    Special,
    Tolls,
    Other,
}
