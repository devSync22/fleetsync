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
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using FleetSync.Modules.Fleet.Contracts;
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
    /// A real paid order with a real trip assigned to these people (and started unless <paramref name="started"/> is
    /// false), saved in Orders and Trips. No trip event is published: the room is read from the contracts (DI-45), so a
    /// trip that was assigned before chat listened has its room and coordinator too.
    /// </summary>
    public static async Task<ChatTestOrder> CreateOrderAsync(AuthApiFactory factory, bool started = true)
    {
        var coordinator = await CreateUserAsync(factory, AuthRoles.Coordinator);
        var customer = await CreateUserAsync(factory, AuthRoles.Customer);
        var driver = await CreateUserAsync(factory, AuthRoles.Driver);
        var mechanic = await CreateUserAsync(factory, AuthRoles.Mechanic);
        var order = await TripsTestHelpers.CreateOrderAsync(factory, customerUserId: customer.Id);
        var now = DateTimeOffset.UtcNow;

        var trip = TripsTestHelpers.NewTrip(order);
        trip.Assign(Guid.CreateVersion7(), driver.Id, mechanic.Id, coordinator.Id, null, now);
        if (started)
        {
            trip.Start(driver.Id, 1000, now);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            db.Trips.Add(trip);
            await db.SaveChangesAsync();
        }

        await ChangeOrderAsync(factory, order.Id, saved =>
        {
            saved.ScheduleTrip(trip.Id, trip.TripNumber, coordinator.Id, now);
            if (started)
            {
                saved.StartTrip(driver.Id, now);
            }
        });

        return new ChatTestOrder(order.OrderNumber, order.Id, trip.Id, trip.TripNumber, order.Customer.CompanyName,
            coordinator, customer, driver, mechanic);
    }

    /// <summary>A customer's new order, waiting for review: no coordinator and no trip yet (Nugegoda → Kurunegala).</summary>
    public static async Task<TransportOrder> PlaceOrderAsync(AuthApiFactory factory, Guid customerUserId)
    {
        var now = DateTimeOffset.UtcNow;
        var order = TransportOrder.Submit(
            $"ORD-H{Random.Shared.Next(10_000_000, 99_999_999)}",
            customerUserId,
            customerCompanyId: null,
            new CustomerSnapshot("Lanka Tiles", "Dilini Perera", "077 214 5590", "orders@lankatiles.lk"),
            new Location("No. 215, Nawala Road", "Nugegoda"),
            new Location("Kurunegala Distribution Yard", "Kurunegala"),
            now.AddDays(2),
            now.AddDays(2).AddHours(5),
            new CargoDetails(CargoType.Pallets, "Ceramic tiles", 6200, 12),
            VehicleType.Heavy9t,
            now);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    /// <summary>The coordinator sends the order's quotation and so becomes the room's coordinator (DI-33).</summary>
    public static Task QuoteOrderAsync(AuthApiFactory factory, Guid orderId, Guid coordinatorUserId) =>
        ChangeOrderAsync(factory, orderId, saved => saved.SendQuotation(
            $"QT-H{Random.Shared.Next(10_000_000, 99_999_999)}", VehicleType.Heavy9t, 96,
            [new QuotationLine(QuotationLineKind.Distance, "Distance charge", "96 km × LKR 210", 20160, 0)],
            DateTimeOffset.UtcNow.AddDays(1), null, coordinatorUserId, DateTimeOffset.UtcNow));

    /// <summary>The driver's pickup, delivery and complete steps, then TripCompleted, as the Trips module does.</summary>
    public static async Task CompleteTripAsync(AuthApiFactory factory, ChatTestOrder o)
    {
        var now = DateTimeOffset.UtcNow;
        await ChangeTripAsync(factory, o.TripId, trip =>
        {
            trip.RecordPickup(o.Driver.Id, "Gate officer", PickupCargoCondition.AllLoaded, null, now);
            trip.RecordDelivery(o.Driver.Id, now);
            trip.Complete(o.Driver.Id, 1100, now);
        });
        await ChangeOrderAsync(factory, o.OrderId, saved => saved.Complete(o.Driver.Id, now));
        await PublishAsync(factory, new TripCompleted(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id, now));
    }

    /// <summary>The coordinator cancels the trip and its order, then TripCancelled.</summary>
    public static async Task CancelTripAsync(AuthApiFactory factory, ChatTestOrder o)
    {
        var now = DateTimeOffset.UtcNow;
        await ChangeTripAsync(factory, o.TripId, trip => trip.Cancel(o.Coordinator.Id, "Customer closed the site", now));
        await ChangeOrderAsync(factory, o.OrderId, saved => saved.Cancel("Customer closed the site", o.Coordinator.Id, now));
        await PublishAsync(factory, new TripCancelled(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id,
            o.Coordinator.Id, "Customer closed the site", AwaitsRefund: true, now));
    }

    /// <summary>The coordinator gives an assigned (not started) trip to another driver, then TripUpdated.</summary>
    public static async Task ReassignDriverAsync(AuthApiFactory factory, ChatTestOrder o, Guid newDriver)
    {
        var now = DateTimeOffset.UtcNow;
        await ChangeTripAsync(factory, o.TripId, trip =>
            trip.Assign(Guid.CreateVersion7(), newDriver, o.Mechanic.Id, o.Coordinator.Id, "Driver unwell", now));
        await PublishAsync(factory, new TripUpdated(o.TripId, o.TripNumber, o.OrderId, o.Number, Guid.CreateVersion7(), newDriver,
            o.Mechanic.Id, o.Coordinator.Id, o.Driver.Id, o.Mechanic.Id, now, "Driver unwell", now));
    }

    public static async Task PublishAsync<TEvent>(AuthApiFactory factory, TEvent tripEvent)
        where TEvent : ITripEvent
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TripEventPublisher>().PublishAsync(tripEvent, CancellationToken.None);
    }

    private static async Task ChangeTripAsync(AuthApiFactory factory, Guid tripId, Action<Trip> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        change(await db.Trips.Include(t => t.Assignments).SingleAsync(t => t.Id == tripId));
        await db.SaveChangesAsync();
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
