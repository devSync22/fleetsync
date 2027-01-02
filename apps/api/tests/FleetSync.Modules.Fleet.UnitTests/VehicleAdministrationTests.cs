using FleetSync.Modules.Fleet.Application;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;

namespace FleetSync.Modules.Fleet.UnitTests;

/// <summary>Editing vehicles (KAN-233): the domain rules and the Add / Edit form checks.</summary>
public sealed class VehicleAdministrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 4, 30, 0, TimeSpan.Zero);

    private static Vehicle NewVehicle() => Vehicle.Register(
        "WP CAB-4521", "Isuzu", "NPR", VehicleType.Light5t, 5, "Colombo depot", 84_200, null, Now, 2021, " jalnpr85 0k7100123 ");

    private static SaveVehicleRequest Request(string? plate = "WP CAB-4521") =>
        new(plate, "Isuzu", "NPR", 2021, "JALNPR850K7100123", VehicleType.Light5t, 5, "Colombo depot", 84_200);

    [Fact]
    public void Register_keeps_year_and_normalises_the_chassis_number()
    {
        var vehicle = NewVehicle();

        Assert.Equal(2021, vehicle.ModelYear);
        Assert.Equal("JALNPR850K7100123", vehicle.ChassisNumber);
    }

    [Fact]
    public void UpdateDetails_changes_everything_but_the_plate_and_odometer()
    {
        var vehicle = NewVehicle();

        vehicle.UpdateDetails("Mitsubishi", "Fuso Canter", 2022, null, VehicleType.Heavy9t, 9, "Kurunegala yard");

        Assert.Equal("WP CAB-4521", vehicle.Plate);
        Assert.Equal(84_200, vehicle.CurrentOdometerKm);
        Assert.Equal("Mitsubishi", vehicle.Make);
        Assert.Equal("Fuso Canter", vehicle.Model);
        Assert.Equal(2022, vehicle.ModelYear);
        Assert.Null(vehicle.ChassisNumber);
        Assert.Equal(VehicleType.Heavy9t, vehicle.VehicleType);
        Assert.Equal(9, vehicle.CapacityTonnes);
        Assert.Equal("Kurunegala yard", vehicle.HomeBase);
    }

    [Fact]
    public void A_retired_vehicle_cannot_be_edited_or_brought_back()
    {
        var vehicle = NewVehicle();
        vehicle.ChangeStatus(VehicleStatus.Retired);

        var edit = Assert.Throws<FleetRuleException>(() =>
            vehicle.UpdateDetails("Isuzu", "NPR", 2021, null, VehicleType.Light5t, 5, "Colombo depot"));
        Assert.Equal(FleetErrorCodes.VehicleRetired, edit.Code);

        var revive = Assert.Throws<FleetRuleException>(() => vehicle.ChangeStatus(VehicleStatus.Available));
        Assert.Equal(FleetErrorCodes.VehicleRetired, revive.Code);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("ab 12 cd", "AB12CD")]
    public void NormalizeChassis_upper_cases_and_drops_spaces(string? input, string? expected) =>
        Assert.Equal(expected, Vehicle.NormalizeChassis(input));

    [Fact]
    public void Validate_accepts_a_complete_form()
    {
        var admin = new VehicleAdministration(null!, new FixedClock(Now));

        Assert.Empty(admin.Validate(Request(), isNew: true));
    }

    [Fact]
    public void Validate_names_each_bad_field()
    {
        var admin = new VehicleAdministration(null!, new FixedClock(Now));
        var bad = new SaveVehicleRequest(" ", null, "", 1900, null, (VehicleType)99, 0, "", -1);

        var errors = admin.Validate(bad, isNew: true);

        Assert.Equal(
            ["capacityTonnes", "homeBase", "model", "modelYear", "odometerKm", "plate", "vehicleType"],
            errors.Keys.Order().ToArray());
    }

    [Fact]
    public void Validate_does_not_need_a_plate_when_editing()
    {
        var admin = new VehicleAdministration(null!, new FixedClock(Now));

        Assert.Empty(admin.Validate(Request(plate: null), isNew: false));
    }
}

/// <summary>A clock stopped at one instant (the Fleet test project has no TimeProvider testing package).</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>List filters are parsed by their JSON names, not C# names (minimal APIs bind enums case-sensitively).</summary>
public sealed class FleetEnumParsingTests
{
    [Theory]
    [InlineData("light-5", VehicleType.Light5t)]
    [InlineData("HEAVY-14", VehicleType.Heavy14t)]
    public void Vehicle_types_parse_by_their_wire_name(string value, VehicleType expected)
    {
        Assert.True(FleetSync.Modules.Fleet.Endpoints.FleetEndpointHelpers.TryParseEnum<VehicleType>(value, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("retired", VehicleStatus.Retired)]
    [InlineData("under-maintenance", VehicleStatus.UnderMaintenance)]
    [InlineData(" Out-Of-Service ", VehicleStatus.OutOfService)]
    public void Vehicle_statuses_parse_by_their_kebab_case_name(string value, VehicleStatus expected)
    {
        Assert.True(FleetSync.Modules.Fleet.Endpoints.FleetEndpointHelpers.TryParseEnum<VehicleStatus>(value, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData("Light5t")]
    [InlineData("UnderMaintenance")]
    [InlineData("")]
    [InlineData(null)]
    public void Csharp_names_and_blanks_are_refused(string? value) =>
        Assert.False(FleetSync.Modules.Fleet.Endpoints.FleetEndpointHelpers.TryParseEnum<VehicleStatus>(value, out _)
                     && FleetSync.Modules.Fleet.Endpoints.FleetEndpointHelpers.TryParseEnum<VehicleType>(value, out _));

    [Fact]
    public void Options_list_the_wire_names() =>
        Assert.Equal("available, under-maintenance, out-of-service, retired",
            FleetSync.Modules.Fleet.Endpoints.FleetEndpointHelpers.EnumOptions<VehicleStatus>());
}
