using FleetSync.Modules.Auth.Application.Staff;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Auth.Domain.Applications;

namespace FleetSync.Modules.Auth.UnitTests;

/// <summary>The parts of IStaffDirectory that don't need a database: licence mapping and validity.</summary>
public sealed class StaffDirectoryContractTests
{
    [Theory]
    // The module's LicenceClass is internal, so the test data passes its numeric value.
    [InlineData((int)LicenceClass.Light, DriverLicenceClass.Light)]
    [InlineData((int)LicenceClass.LightLorry, DriverLicenceClass.LightLorry)]
    [InlineData((int)LicenceClass.Heavy, DriverLicenceClass.Heavy)]
    [InlineData((int)LicenceClass.HeavyTrailer, DriverLicenceClass.HeavyTrailer)]
    public void EveryLicenceClass_MapsToTheSameContractValue(int internalClass, DriverLicenceClass expected) =>
        Assert.Equal(expected, StaffDirectory.ToContract((LicenceClass)internalClass));

    [Fact]
    public void EveryInternalLicenceClass_HasAContractValue() =>
        Assert.Equal(Enum.GetValues<LicenceClass>().Length, Enum.GetValues<DriverLicenceClass>().Length);

    [Fact]
    public void ContractLicenceClasses_SerializeAsTheMobileAppStrings()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            Enum.GetValues<DriverLicenceClass>(),
            new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });

        Assert.Equal("""["light","light-lorry","heavy","heavy-trailer"]""", json);
    }

    [Theory]
    [InlineData("2027-03-01", "2027-03-01", true)] // expires on the day: still valid that day
    [InlineData("2027-03-01", "2027-02-28", true)]
    [InlineData("2027-03-01", "2027-03-02", false)]
    public void LicenceValidOn_ComparesTheExpiryWithTheDate(string expiry, string date, bool expected)
    {
        var driver = Driver(DateOnly.Parse(expiry, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, driver.LicenceValidOn(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void LicenceValidOn_IsFalse_WhenTheExpiryWasNeverRecorded() =>
        Assert.False(Driver(null).LicenceValidOn(new DateOnly(2026, 1, 1)));

    private static StaffDriver Driver(DateOnly? expiry) =>
        new(Guid.NewGuid(), "Test Driver", null, null, true, DriverLicenceClass.Heavy, expiry);
}
