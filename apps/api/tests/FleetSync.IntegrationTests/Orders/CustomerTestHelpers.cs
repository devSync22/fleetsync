using System.Net.Http.Headers;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using FleetSync.Modules.Auth.Infrastructure.Security;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Orders;

/// <summary>A real customer account (identity user, CUSTOMER row and, usually, a company) created for a test.</summary>
internal sealed record TestCustomer(Guid UserId, Guid? CompanyId, string CompanyName, string Email, string FullName, string? Phone);

/// <summary>Creates customer accounts and companies straight in the identity tables, and signs requests as them.</summary>
internal static class CustomerTestHelpers
{
    /// <summary>A customer in a new company of their own (or in <paramref name="sameCompanyAs"/>'s company).</summary>
    public static async Task<TestCustomer> CreateCustomerAsync(
        AuthApiFactory factory,
        bool active = true,
        bool withCompany = true,
        TestCustomer? sameCompanyAs = null,
        string phone = "077 214 5590")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleAssignment>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var companyName = sameCompanyAs?.CompanyName ?? OrdersTestHelpers.UniqueCompany();
        Guid? companyId = sameCompanyAs?.CompanyId;
        if (withCompany && companyId is null)
        {
            var company = new CustomerCompany(
                companyName, $"PV T{Guid.NewGuid():N}"[..20], "No. 1, Test Road, Colombo 01", DateTimeOffset.UtcNow);
            db.CustomerCompanies.Add(company);
            companyId = company.Id;
        }

        var email = AuthTestHelpers.UniqueEmail("customer");
        var fullName = $"Test Customer {Guid.NewGuid().ToString("N")[..6]}";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            PhoneNumber = phone,
            IsActive = active,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        Assert.True((await users.CreateAsync(user, AuthTestHelpers.Password)).Succeeded);
        Assert.True((await roles.AssignAsync(user, AuthRoles.Customer, new Customer(user.Id, companyId))).Succeeded);
        await db.SaveChangesAsync();

        return new TestCustomer(user.Id, companyId, companyName, email, fullName, phone);
    }

    /// <summary>A client signed in as this customer (a real access token with the "customer" role).</summary>
    public static HttpClient ClientFor(AuthApiFactory factory, TestCustomer customer)
    {
        var issuer = factory.Services.GetRequiredService<AccessTokenIssuer>();
        var user = new ApplicationUser { Id = customer.UserId, Email = customer.Email, FullName = customer.FullName };
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", issuer.Issue(user, [AuthRoles.Customer]).Token);
        return client;
    }

    /// <summary>
    /// Saves an order for the customer's company straight through the domain (for list tests that need many orders
    /// or older ones). <paramref name="daysAgo"/> sets when it was placed. A quoted order's quotation is valid until
    /// <paramref name="validUntil"/> (default: a day from now; a past time makes it due for expiry) and was prepared
    /// by <paramref name="preparedBy"/> (default: an unknown user).
    /// </summary>
    public static async Task<string> CreateCompanyOrderAsync(
        AuthApiFactory factory,
        TestCustomer customer,
        bool quoted = false,
        double daysAgo = 0,
        string destinationCity = "Kurunegala",
        DateTimeOffset? validUntil = null,
        Guid? preparedBy = null)
    {
        var now = DateTimeOffset.UtcNow;
        var validity = validUntil ?? now.AddDays(1);
        // Placed (and quoted) early enough that the quotation was valid when it was sent.
        var placed = new[] { now.AddDays(-daysAgo).AddMinutes(-1), validity.AddHours(-1) }.Min();
        var number = $"ORD-T{Random.Shared.Next(10_000_000, 99_999_999)}";
        var order = TransportOrder.Submit(
            number,
            customer.UserId,
            customer.CompanyId,
            new CustomerSnapshot(customer.CompanyName, customer.FullName, customer.Phone, customer.Email),
            new Location("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "077 214 5590"),
            new Location("Distribution Yard", destinationCity, "Chamara Bandara", "037 222 1234"),
            now.AddDays(2),
            null,
            new CargoDetails(CargoType.Pallets, "Ceramic tiles", 6200, 12, Name: "Ceramic tiles"),
            null,
            placed);

        if (quoted)
        {
            order.SendQuotation(
                $"QT-T{Random.Shared.Next(10_000_000, 99_999_999)}",
                VehicleType.Heavy9t,
                96,
                [
                    new QuotationLine(QuotationLineKind.Distance, "Distance charge", "96 km × LKR 210", 20160, 0),
                    new QuotationLine(QuotationLineKind.Load, "Load charge", "6.2 t", 7500, 1),
                ],
                validity,
                null,
                preparedBy ?? Guid.CreateVersion7(),
                placed.AddSeconds(30));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return number;
    }
}
