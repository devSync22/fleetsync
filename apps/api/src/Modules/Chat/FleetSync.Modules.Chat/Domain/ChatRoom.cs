namespace FleetSync.Modules.Chat.Domain;

/// <summary>
/// Chat's own copy of who is on an order and the order's and trip's status (chat-module-plan.md §2, DI-45). Filled from
/// the Trips events and the Orders contract, because no contract can be asked "who is on this order" (DI-45). User and
/// order ids are plain columns, never foreign keys (ADR-0002).
/// </summary>
internal sealed class ChatRoom
{
    // Required by EF Core.
    private ChatRoom()
    {
    }

    public ChatRoom(Guid orderId, string orderNumber)
    {
        OrderId = orderId;
        OrderNumber = orderNumber;
    }

    public Guid OrderId { get; private set; }

    public string OrderNumber { get; private set; } = string.Empty;

    public Guid TripId { get; set; }

    public string TripNumber { get; set; } = string.Empty;

    public Guid CustomerUserId { get; set; }

    /// <summary>The customer's company, shown on the room and searched.</summary>
    public string CustomerName { get; set; } = string.Empty;

    /// <summary>Orders API value (<c>trip-scheduled</c>, <c>in-progress</c>…).</summary>
    public string OrderStatus { get; set; } = string.Empty;

    /// <summary>Trips API value: <c>assigned</c>, <c>in-progress</c>, <c>completed</c> or <c>cancelled</c>.</summary>
    public string TripStatus { get; set; } = string.Empty;

    public Guid? CoordinatorUserId { get; set; }

    public Guid? DriverUserId { get; set; }

    public Guid? MechanicUserId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public IEnumerable<Guid> MemberIds => new Guid?[] { CustomerUserId, CoordinatorUserId, DriverUserId, MechanicUserId }.OfType<Guid>();
}
