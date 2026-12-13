using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Participants;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>A real signed-in user (Identity account + JWT) for chat tests.</summary>
internal sealed record ChatTestUser(Guid Id, string Name, HttpClient Client);

/// <summary>An order in the in-memory resolver with one real user per role.</summary>
internal sealed record ChatTestOrder(string Number, ChatTestUser Coordinator, ChatTestUser Customer, ChatTestUser Driver, ChatTestUser Mechanic);

internal static class ChatTestHelpers
{
    /// <summary>Creates an account with the role (and its EER subtype row) and returns a client signed in as it.</summary>
    public static async Task<ChatTestUser> CreateUserAsync(AuthApiFactory factory, string role)
    {
        var email = AuthTestHelpers.UniqueEmail(role);
        var name = $"Test {role} {Guid.NewGuid().ToString("N")[..6]}";
        Guid id;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleAssignment>();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = name,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            Assert.True((await users.CreateAsync(user, AuthTestHelpers.Password)).Succeeded);

            object subtype = role switch
            {
                AuthRoles.Coordinator => new OperationalCoordinator(user.Id),
                AuthRoles.Mechanic => new Mechanic(user.Id),
                AuthRoles.Owner => new FleetOwner(user.Id),
                AuthRoles.Driver => new Driver(user.Id, $"T-{Guid.NewGuid():N}"[..20], LicenceClass.Heavy, null),
                AuthRoles.Customer => NewCustomer(db, user.Id),
                _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
            };
            Assert.True((await roles.AssignAsync(user, role, subtype)).Succeeded);
            await db.SaveChangesAsync();
            id = user.Id;
        }

        return new ChatTestUser(id, name, await AuthTestHelpers.SignedInClientAsync(factory, email));
    }

    /// <summary>A new order with a coordinator (unless left out), customer, driver and mechanic.</summary>
    public static async Task<ChatTestOrder> CreateOrderAsync(
        AuthApiFactory factory, string orderStatus = "in-progress", string? tripStatus = "in-progress", bool withCoordinator = true)
    {
        var order = new ChatTestOrder(
            $"ORD-T{Random.Shared.Next(100_000, 999_999)}",
            await CreateUserAsync(factory, AuthRoles.Coordinator),
            await CreateUserAsync(factory, AuthRoles.Customer),
            await CreateUserAsync(factory, AuthRoles.Driver),
            await CreateUserAsync(factory, AuthRoles.Mechanic));

        List<ChatMember> members =
        [
            new(order.Customer.Id, order.Customer.Name, ChatRole.Customer, "Customer · Test Co", "077 111 1111"),
            new(order.Driver.Id, order.Driver.Name, ChatRole.Driver, "Driver · WP LB-7702", "077 222 2222"),
            new(order.Mechanic.Id, order.Mechanic.Name, ChatRole.Mechanic, "Mechanic · MEC-009", "077 333 3333"),
        ];
        if (withCoordinator)
        {
            members.Add(new(order.Coordinator.Id, order.Coordinator.Name, ChatRole.Coordinator, "Coordinator", "077 444 4444"));
        }

        await Resolver(factory).SaveAsync(new ChatOrder(
            Guid.NewGuid(), order.Number, Guid.NewGuid(), "TRP-T1", "Test Co", "Colombo 10 → Negombo", orderStatus, tripStatus, members));
        return order;
    }

    /// <summary>Changes the order's statuses (e.g. completes it), keeping its members.</summary>
    public static async Task SetStatusAsync(AuthApiFactory factory, string orderNumber, string orderStatus, string? tripStatus)
    {
        var resolver = Resolver(factory);
        var order = (await resolver.FindOrderAsync(orderNumber, CancellationToken.None))!;
        await resolver.SaveAsync(order with { OrderStatus = orderStatus, TripStatus = tripStatus });
    }

    public static Task<HttpResponseMessage> SendAsync(
        ChatTestUser from, string orderNumber, Guid to, string text = "Hello", Guid? clientMessageId = null) =>
        from.Client.PostAsJsonAsync(
            $"/api/chat/rooms/{orderNumber}/threads/{to}/messages",
            new { clientMessageId = clientMessageId ?? Guid.NewGuid(), text });

    public static async Task<JsonElement> GetJsonAsync(ChatTestUser user, string url) =>
        await AuthTestHelpers.ReadJsonAsync(await user.Client.GetAsync(url));

    private static InMemoryChatParticipantResolver Resolver(AuthApiFactory factory) =>
        factory.Services.GetRequiredService<InMemoryChatParticipantResolver>();

    private static Customer NewCustomer(AuthDbContext db, Guid userId)
    {
        // Business registration numbers are unique (Auth), so each test company gets its own.
        var company = new CustomerCompany("Test Co (Pvt) Ltd", $"PV {Guid.NewGuid():N}"[..20], "No. 1, Test Road, Colombo 01", DateTimeOffset.UtcNow);
        db.CustomerCompanies.Add(company);
        return new Customer(userId, company.Id);
    }
}
