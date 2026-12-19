using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using FleetSync.IntegrationTests.Trips;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Application;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>A real signed-in user (Identity account + JWT) for chat tests.</summary>
internal sealed record ChatTestUser(Guid Id, string Name, HttpClient Client);

/// <summary>A real order and trip with one real user per role.</summary>
internal sealed record ChatTestOrder(
    string Number, Guid OrderId, Guid TripId, string TripNumber, string CompanyName,
    ChatTestUser Coordinator, ChatTestUser Customer, ChatTestUser Driver, ChatTestUser Mechanic);

internal static class ChatTestHelpers
{
    public static readonly Dictionary<string, string> Phones = new()
    {
        [AuthRoles.Customer] = "077 111 1111", [AuthRoles.Driver] = "077 222 2222", [AuthRoles.Mechanic] = "077 333 3333",
        [AuthRoles.Coordinator] = "077 444 4444", [AuthRoles.Owner] = "077 555 5555",
    };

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
                PhoneNumber = Phones[role],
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

    /// <summary>
    /// A real paid order, scheduled and started in Orders, whose chat room is built the way it is in production: by the
    /// trip events going through the Trips publisher. Without a coordinator only TripStarted is published, like a trip
    /// that was assigned before chat listened (DI-45).
    /// </summary>
    public static async Task<ChatTestOrder> CreateOrderAsync(AuthApiFactory factory, bool withCoordinator = true)
    {
        var coordinator = await CreateUserAsync(factory, AuthRoles.Coordinator);
        var customer = await CreateUserAsync(factory, AuthRoles.Customer);
        var driver = await CreateUserAsync(factory, AuthRoles.Driver);
        var mechanic = await CreateUserAsync(factory, AuthRoles.Mechanic);
        var order = await TripsTestHelpers.CreateOrderAsync(factory, customerUserId: customer.Id);
        var o = new ChatTestOrder(order.OrderNumber, order.Id, Guid.CreateVersion7(), $"TRP-T{Random.Shared.Next(10_000_000, 99_999_999)}",
            order.Customer.CompanyName, coordinator, customer, driver, mechanic);

        await ChangeOrderAsync(factory, o.OrderId, saved =>
        {
            saved.ScheduleTrip(o.TripId, o.TripNumber, coordinator.Id, DateTimeOffset.UtcNow);
            saved.StartTrip(driver.Id, DateTimeOffset.UtcNow);
        });

        if (withCoordinator)
        {
            await PublishAsync(factory, new TripAssigned(o.TripId, o.TripNumber, o.OrderId, o.Number, Guid.CreateVersion7(),
                driver.Id, mechanic.Id, coordinator.Id, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        }

        await StartTripAsync(factory, o);
        return o;
    }

    /// <summary>Publishes TripStarted again (a repeat changes nothing).</summary>
    public static Task StartTripAsync(AuthApiFactory factory, ChatTestOrder o) =>
        PublishAsync(factory, new TripStarted(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id, DateTimeOffset.UtcNow));

    /// <summary>Completes the order in Orders and publishes TripCompleted, as the driver's complete step does.</summary>
    public static async Task CompleteTripAsync(AuthApiFactory factory, ChatTestOrder o)
    {
        await ChangeOrderAsync(factory, o.OrderId, saved => saved.Complete(o.Driver.Id, DateTimeOffset.UtcNow));
        await PublishAsync(factory, new TripCompleted(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id, DateTimeOffset.UtcNow));
    }

    /// <summary>The coordinator gives the trip to another driver (TripUpdated).</summary>
    public static Task ReassignDriverAsync(AuthApiFactory factory, ChatTestOrder o, Guid newDriver) =>
        PublishAsync(factory, new TripUpdated(o.TripId, o.TripNumber, o.OrderId, o.Number, Guid.CreateVersion7(), newDriver,
            o.Mechanic.Id, o.Coordinator.Id, o.Driver.Id, o.Mechanic.Id, DateTimeOffset.UtcNow, "Driver unwell", DateTimeOffset.UtcNow));

    private static async Task PublishAsync<TEvent>(AuthApiFactory factory, TEvent tripEvent)
        where TEvent : ITripEvent
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TripEventPublisher>().PublishAsync(tripEvent, CancellationToken.None);
    }

    private static async Task ChangeOrderAsync(AuthApiFactory factory, Guid orderId, Action<TransportOrder> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        change(await db.Orders.SingleAsync(x => x.Id == orderId));
        await db.SaveChangesAsync();
    }

    public static Task<HttpResponseMessage> SendAsync(
        ChatTestUser from, string orderNumber, Guid to, string text = "Hello", Guid? clientMessageId = null) =>
        from.Client.PostAsJsonAsync(
            $"/api/chat/rooms/{orderNumber}/threads/{to}/messages",
            new { clientMessageId = clientMessageId ?? Guid.NewGuid(), text });

    public static async Task<JsonElement> GetJsonAsync(ChatTestUser user, string url) =>
        await AuthTestHelpers.ReadJsonAsync(await user.Client.GetAsync(url));

    private static Customer NewCustomer(AuthDbContext db, Guid userId)
    {
        // Business registration numbers are unique (Auth), so each test company gets its own.
        var company = new CustomerCompany("Test Co (Pvt) Ltd", $"PV {Guid.NewGuid():N}"[..20], "No. 1, Test Road, Colombo 01", DateTimeOffset.UtcNow);
        db.CustomerCompanies.Add(company);
        return new Customer(userId, company.Id);
    }
}
