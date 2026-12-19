using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Chat.Infrastructure.Participants;

/// <summary>
/// Rooms from chat's own <see cref="ChatRoom"/> rows (kept current by <see cref="ChatRoomUpdater"/>), with names and
/// phones from the Auth contract (<see cref="IStaffDirectory.FindUsersAsync"/>).
/// </summary>
internal sealed class ChatParticipantResolver(ChatDbContext db, IStaffDirectory directory) : IChatParticipantResolver
{
    public async Task<ChatOrder?> FindOrderAsync(string orderNumber, CancellationToken cancellationToken)
    {
        // Order numbers are stored upper case (ORD-1053); the room id in a URL may not be.
        var number = orderNumber.ToUpperInvariant();
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.OrderNumber == number, cancellationToken);
        return room is null ? null : (await ToOrdersAsync([room], cancellationToken))[0];
    }

    public async Task<IReadOnlyList<ChatOrder>> OrdersForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CustomerUserId == userId || r.CoordinatorUserId == userId
                        || r.DriverUserId == userId || r.MechanicUserId == userId)
            .ToListAsync(cancellationToken);
        return await ToOrdersAsync(rooms, cancellationToken);
    }

    private async Task<IReadOnlyList<ChatOrder>> ToOrdersAsync(List<ChatRoom> rooms, CancellationToken cancellationToken)
    {
        var users = (await directory.FindUsersAsync(rooms.SelectMany(r => r.MemberIds).ToHashSet(), cancellationToken))
            .ToDictionary(u => u.UserId);

        ChatMember Member(Guid id, ChatRole role, string detail) =>
            users.TryGetValue(id, out var user)
                ? new ChatMember(id, user.FullName, role, detail, user.Phone)
                : new ChatMember(id, role.ToString(), role, detail, null);

        return rooms.Select(r =>
        {
            List<ChatMember> members = [Member(r.CustomerUserId, ChatRole.Customer, $"Customer · {r.CustomerName}")];
            if (r.CoordinatorUserId is { } coordinator)
            {
                members.Add(Member(coordinator, ChatRole.Coordinator, "Coordinator"));
            }

            // shortcut: the plan's "Driver · <plate>" needs the vehicle (TripAssigned has its id, Fleet.Contracts the plate); add it with the room list design pass.
            if (r.DriverUserId is { } driver)
            {
                members.Add(Member(driver, ChatRole.Driver, "Driver"));
            }

            if (r.MechanicUserId is { } mechanic)
            {
                members.Add(Member(mechanic, ChatRole.Mechanic, "Mechanic"));
            }

            // shortcut: Route is empty, no contract gives the pickup and destination cities after scheduling (DI-45).
            return new ChatOrder(r.OrderId, r.OrderNumber, r.TripId, r.TripNumber, r.CustomerName, "", r.OrderStatus,
                r.TripStatus, members);
        }).ToList();
    }
}
