using FleetSync.IntegrationTests.Orders;
using FleetSync.Modules.Auth.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>ICustomerDirectory (the Auth contract the Orders module uses) against PostgreSQL.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class CustomerDirectoryTests(AuthApiFactory factory)
{
    private async Task<CustomerProfile?> FindAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICustomerDirectory>().FindCustomerAsync(userId);
    }

    [Fact]
    public async Task FindCustomer_ReturnsTheAccountAndItsCompany()
    {
        var customer = await CreateCustomerAsync(factory, phone: "0712345678");

        var profile = await FindAsync(customer.UserId);

        Assert.NotNull(profile);
        Assert.Equal(customer.UserId, profile.UserId);
        Assert.Equal(customer.FullName, profile.FullName);
        Assert.Equal(customer.Email, profile.Email);
        Assert.Equal("0712345678", profile.Phone);
        Assert.True(profile.IsActive);
        Assert.Equal(customer.CompanyId, profile.CompanyId);
        Assert.Equal(customer.CompanyName, profile.CompanyName);
    }

    [Fact]
    public async Task FindCustomer_ReturnsDeactivatedAccounts_WithIsActiveFalse()
    {
        var customer = await CreateCustomerAsync(factory, active: false);

        var profile = await FindAsync(customer.UserId);

        Assert.NotNull(profile);
        Assert.False(profile.IsActive);
    }

    [Fact]
    public async Task FindCustomer_WithoutACompany_HasNoCompany()
    {
        var customer = await CreateCustomerAsync(factory, withCompany: false);

        var profile = await FindAsync(customer.UserId);

        Assert.NotNull(profile);
        Assert.Null(profile.CompanyId);
        Assert.Null(profile.CompanyName);
    }

    [Fact]
    public async Task FindCustomer_IsNullForStaffAndUnknownIds()
    {
        var driver = await CreateDriverAsync(factory);

        Assert.Null(await FindAsync(driver));
        Assert.Null(await FindAsync(Guid.NewGuid()));
    }
}
