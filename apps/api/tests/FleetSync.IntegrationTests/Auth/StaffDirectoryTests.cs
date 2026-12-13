using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Auth.Domain.Applications;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>IStaffDirectory (the Auth contract other modules use) against PostgreSQL.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StaffDirectoryTests(AuthApiFactory factory)
{
    private async Task<T> WithDirectoryAsync<T>(Func<IStaffDirectory, Task<T>> read)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<IStaffDirectory>());
    }

    [Fact]
    public async Task ActiveDrivers_IncludeLicenceDetails_AndLeaveOutDeactivatedAccounts()
    {
        var expiry = new DateOnly(2030, 6, 30);
        var active = await CreateDriverAsync(factory, LicenceClass.HeavyTrailer, expiry, phone: "0711111111");
        var deactivated = await CreateDriverAsync(factory, active: false);

        var drivers = await WithDirectoryAsync(d => d.ListActiveDriversAsync());

        var driver = Assert.Single(drivers, d => d.UserId == active);
        Assert.Equal(DriverLicenceClass.HeavyTrailer, driver.LicenceClass);
        Assert.Equal(expiry, driver.LicenceExpiry);
        Assert.Equal("0711111111", driver.Phone);
        Assert.True(driver.IsActive);
        Assert.DoesNotContain(drivers, d => d.UserId == deactivated);
    }

    [Fact]
    public async Task ActiveDrivers_AreOrderedByName_AndContainOnlyDrivers()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var zed = await CreateDriverAsync(factory, name: $"Zz Driver {suffix}");
        var aaron = await CreateDriverAsync(factory, name: $"Aa Driver {suffix}");
        var mechanic = await CreateMechanicAsync(factory);

        var drivers = await WithDirectoryAsync(d => d.ListActiveDriversAsync());

        // Sorted by the database collation, so compare two known names rather than the whole list.
        var ids = drivers.Select(d => d.UserId).ToList();
        Assert.True(ids.IndexOf(aaron) >= 0 && ids.IndexOf(aaron) < ids.IndexOf(zed));
        Assert.DoesNotContain(drivers, d => d.UserId == mechanic);
    }

    [Fact]
    public async Task ActiveMechanics_LeaveOutDeactivatedAccounts_AndDrivers()
    {
        var active = await CreateMechanicAsync(factory, phone: "0722222222");
        var deactivated = await CreateMechanicAsync(factory, active: false);
        var driver = await CreateDriverAsync(factory);

        var mechanics = await WithDirectoryAsync(d => d.ListActiveMechanicsAsync());

        Assert.Equal("0722222222", Assert.Single(mechanics, m => m.UserId == active).Phone);
        Assert.DoesNotContain(mechanics, m => m.UserId == deactivated);
        Assert.DoesNotContain(mechanics, m => m.UserId == driver);
    }

    [Fact]
    public async Task FindDriver_ReturnsDeactivatedDriversToo_ButNotOtherRoles()
    {
        var deactivated = await CreateDriverAsync(factory, noExpiry: true, active: false);
        var mechanic = await CreateMechanicAsync(factory);

        var driver = await WithDirectoryAsync(d => d.FindDriverAsync(deactivated));
        var notADriver = await WithDirectoryAsync(d => d.FindDriverAsync(mechanic));

        Assert.NotNull(driver);
        Assert.False(driver.IsActive);
        Assert.Null(driver.LicenceExpiry);
        Assert.Null(notADriver);
    }

    [Fact]
    public async Task FindMechanic_ReturnsTheMechanic_AndNullForADriver()
    {
        var mechanic = await CreateMechanicAsync(factory);
        var driver = await CreateDriverAsync(factory);

        Assert.Equal(mechanic, (await WithDirectoryAsync(d => d.FindMechanicAsync(mechanic)))?.UserId);
        Assert.Null(await WithDirectoryAsync(d => d.FindMechanicAsync(driver)));
    }

    [Fact]
    public async Task FindUsers_ReturnsEachKnownUserOnceWithItsRole_AndSkipsUnknownIds()
    {
        var driver = await CreateDriverAsync(factory);
        var mechanic = await CreateMechanicAsync(factory);
        var coordinator = await CreateCoordinatorAsync(factory);

        var users = await WithDirectoryAsync(d => d.FindUsersAsync([driver, mechanic, coordinator, driver, Guid.NewGuid()]));

        Assert.Equal(3, users.Count);
        Assert.Equal("driver", users.Single(u => u.UserId == driver).Role);
        Assert.Equal("mechanic", users.Single(u => u.UserId == mechanic).Role);
        Assert.Equal("coordinator", users.Single(u => u.UserId == coordinator).Role);
        Assert.Empty(await WithDirectoryAsync(d => d.FindUsersAsync([])));
    }
}
