using FleetSync.Modules.Auth.Application.Users;

namespace FleetSync.Modules.Auth.UnitTests;

/// <summary>Field rules for the Fleet Administrator's Create user and Change role requests (KAN-233).</summary>
public sealed class CreateStaffUserRequestValidatorTests
{
    private readonly CreateStaffUserRequestValidator _validator = new();

    private static CreateStaffUserRequest Valid(string role = "mechanic") =>
        new("Nimal Fernando", "901234567V", "nimal@example.com", "0771234567", role);

    [Fact]
    public void Valid_mechanic_passes() => Assert.True(_validator.Validate(Valid()).IsValid);

    [Fact]
    public void Valid_driver_with_licence_passes() =>
        Assert.True(_validator.Validate(Valid("driver") with { LicenceNumber = "B1234567", LicenceClass = "heavy" }).IsValid);

    [Fact]
    public void Driver_needs_licence_number_and_class()
    {
        var result = _validator.Validate(Valid("driver"));

        Assert.Contains(result.Errors, e => e.PropertyName == "LicenceNumber");
        Assert.Contains(result.Errors, e => e.PropertyName == "LicenceClass");
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("fleet-administrator")]
    [InlineData("pilot")]
    public void Only_staff_roles_can_be_created(string role) =>
        Assert.Contains(_validator.Validate(Valid(role)).Errors, e => e.PropertyName == "Role");

    [Fact]
    public void Contact_details_follow_the_staff_form_rules()
    {
        var result = _validator.Validate(Valid() with { Nic = "123", Email = "not-an-email", Mobile = "12" });

        Assert.Contains(result.Errors, e => e.PropertyName == "Nic");
        Assert.Contains(result.Errors, e => e.PropertyName == "Email");
        Assert.Contains(result.Errors, e => e.PropertyName == "Mobile");
    }
}

public sealed class ChangeUserRoleRequestValidatorTests
{
    private readonly ChangeUserRoleRequestValidator _validator = new();

    [Fact]
    public void Reason_is_required() =>
        Assert.Contains(_validator.Validate(new ChangeUserRoleRequest("mechanic", " ")).Errors, e => e.PropertyName == "Reason");

    [Fact]
    public void A_new_driver_needs_a_licence() =>
        Assert.Contains(_validator.Validate(new ChangeUserRoleRequest("driver", "Passed the heavy vehicle test")).Errors,
            e => e.PropertyName == "LicenceNumber");

    [Fact]
    public void Moving_to_coordinator_with_a_reason_passes() =>
        Assert.True(_validator.Validate(new ChangeUserRoleRequest("coordinator", "Moved to the planning desk")).IsValid);

    [Fact]
    public void Customer_is_not_a_target_role() =>
        Assert.Contains(_validator.Validate(new ChangeUserRoleRequest("customer", "x")).Errors, e => e.PropertyName == "Role");
}
