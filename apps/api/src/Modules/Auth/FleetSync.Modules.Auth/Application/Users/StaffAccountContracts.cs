using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Domain.Applications;
using FluentValidation;

namespace FleetSync.Modules.Auth.Application.Users;

/// <summary>
/// Body of POST /api/auth/users: a Fleet Administrator creates a staff account (KAN-233, "Admin — User accounts /
/// Create user"). The person gets an activation link and chooses their own password, exactly like an approved staff
/// application, so no password is ever chosen or seen by the administrator.
/// </summary>
internal sealed record CreateStaffUserRequest(
    string FullName,
    string Nic,
    string Email,
    string Mobile,
    // "driver", "mechanic", "coordinator" or "owner". Fleet Administrators are created by an operator, never here.
    string Role,
    // Drivers only.
    string? LicenceNumber = null,
    // Drivers only: "light", "light-lorry", "heavy" or "heavy-trailer".
    string? LicenceClass = null,
    // Drivers only, optional: yyyy-MM-dd.
    string? LicenceExpiry = null);

/// <summary>
/// The account is created when the person opens the activation link, so this answers with the approved
/// application that holds the link (it also appears in the Applications list as approved).
/// </summary>
internal sealed record CreateStaffUserResponse(
    Guid ApplicationId,
    string Reference,
    string FullName,
    string Email,
    ApplicantRole Role,
    DateTimeOffset ActivationLinkExpiresAt);

/// <summary>
/// Body of PUT /api/auth/users/{id}/role. <see cref="Reason"/> is required and kept in the audit log.
/// Moving someone to driver needs their licence details (the DRIVER subtype row holds them).
/// </summary>
internal sealed record ChangeUserRoleRequest(
    string Role,
    string Reason,
    string? LicenceNumber = null,
    string? LicenceClass = null,
    string? LicenceExpiry = null);

/// <summary>Answer of POST /api/auth/users/{id}/password-reset: where the link went.</summary>
internal sealed record PasswordResetSentResponse(string Email);

internal sealed class CreateStaffUserRequestValidator : AbstractValidator<CreateStaffUserRequest>
{
    public CreateStaffUserRequestValidator()
    {
        // Same field rules as the staff application form, so both ways in accept the same data.
        RuleFor(r => r.FullName).PersonName();
        RuleFor(r => r.Nic).Nic();
        RuleFor(r => r.Email).Email();
        RuleFor(r => r.Mobile).SriLankanMobile();

        RuleFor(r => r.Role)
            .Must(role => SubmitStaffApplicationCommandValidator.TryParseStaffRole(role, out _))
            .WithMessage("Choose a role: driver, mechanic, coordinator, owner.");

        When(r => IsDriver(r.Role), () => DriverLicenceRules.Apply(this, r => r.LicenceNumber, r => r.LicenceClass, r => r.LicenceExpiry));
    }

    private static bool IsDriver(string? role) =>
        SubmitStaffApplicationCommandValidator.TryParseStaffRole(role, out var parsed) && parsed == ApplicantRole.Driver;
}

internal sealed class ChangeUserRoleRequestValidator : AbstractValidator<ChangeUserRoleRequest>
{
    public ChangeUserRoleRequestValidator()
    {
        RuleFor(r => r.Role)
            .Must(role => SubmitStaffApplicationCommandValidator.TryParseStaffRole(role, out _))
            .WithMessage("Choose a role: driver, mechanic, coordinator, owner.");

        RuleFor(r => r.Reason)
            .NotEmpty().WithMessage("Give a reason; it is kept in the audit log.")
            .MaximumLength(500);

        When(r => SubmitStaffApplicationCommandValidator.TryParseStaffRole(r.Role, out var role) && role == ApplicantRole.Driver,
            () => DriverLicenceRules.Apply(this, r => r.LicenceNumber, r => r.LicenceClass, r => r.LicenceExpiry));
    }
}

/// <summary>The licence rules a new driver must pass, shared by Create user and Change role.</summary>
internal static class DriverLicenceRules
{
    public static void Apply<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, string?>> number,
        System.Linq.Expressions.Expression<Func<T, string?>> licenceClass,
        System.Linq.Expressions.Expression<Func<T, string?>> expiry)
    {
        validator.RuleFor(number)
            .NotEmpty().WithMessage("Enter the driving licence number.")
            .MaximumLength(30);

        validator.RuleFor(licenceClass)
            .Must(value => ApiEnum.TryParse<LicenceClass>(value, out _))
            .WithMessage($"Choose a licence class: {ApiEnum.Options<LicenceClass>()}.");

        validator.RuleFor(expiry).LicenceExpiry();
    }
}
