using FleetSync.Modules.Auth.Application.Abstractions;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Application.Sessions;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Auditing;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using FleetSync.Modules.Auth.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Auth.Application.Users;

/// <summary>
/// Fleet Administrator account tools from KAN-233 ("Manage User Accounts"): create a staff account, change a
/// staff member's role and send someone a password reset link. Only the Fleet Administrator calls these (DI-01, DI-02).
/// </summary>
internal sealed class StaffAccountService(
    AuthDbContext db,
    UserManager<ApplicationUser> userManager,
    RoleAssignment roles,
    SessionService sessions,
    OneTimeTokenService oneTimeTokens,
    UserAdministrationService users,
    IReferenceNumberGenerator references,
    IEmailSender emailSender,
    AuthEmails emails,
    AuditTrail audit,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    /// <summary>The roles that can be created here and swapped between (customers and administrators can't).</summary>
    private static readonly string[] SwappableRoles = [AuthRoles.Driver, AuthRoles.Mechanic, AuthRoles.Coordinator, AuthRoles.Owner];

    /// <summary>
    /// Creates a staff account the same way an approved staff application does: an application row (already
    /// approved by this administrator) holds an activation link, and the account itself is created when the person
    /// opens the link and chooses a password (AccountActivationService). Reusing that path keeps one way of
    /// provisioning staff: the same duplicate checks, role assignment and audit trail.
    /// </summary>
    public async Task<Result<CreateStaffUserResponse>> CreateAsync(
        CreateStaffUserRequest request,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var email = FieldRules.NormalizeEmail(request.Email);
        var normalizedEmail = UserApplication.NormalizeEmail(email);
        var nic = FieldRules.NormalizeNic(request.Nic);
        ApiEnum.TryParse<ApplicantRole>(request.Role, out var role);
        var licenceNumber = role == ApplicantRole.Driver ? request.LicenceNumber?.Trim().ToUpperInvariant() : null;

        if (await userManager.FindByEmailAsync(email) is not null)
        {
            return AuthErrors.EmailAlreadyRegistered;
        }

        // A pending or approved-but-not-activated application already covers this person.
        var hasOpenApplication = await db.UserApplications.AnyAsync(
            a => (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Approved)
                 && (a.NormalizedEmail == normalizedEmail || a.Nic == nic),
            cancellationToken);
        if (hasOpenApplication)
        {
            return AuthErrors.ApplicationDuplicate;
        }

        if (licenceNumber is not null && await db.Drivers.AnyAsync(d => d.LicenceNumber == licenceNumber, cancellationToken))
        {
            return AuthErrors.LicenceTaken;
        }

        var now = clock.GetUtcNow();
        LicenceClass? licenceClass = ApiEnum.TryParse<LicenceClass>(request.LicenceClass, out var parsedClass) ? parsedClass : null;
        DateOnly? licenceExpiry = FieldRules.TryParseDate(request.LicenceExpiry, out var expiry) ? expiry : null;

        // No documents: the administrator checks the person's papers themselves before creating the account.
        var application = UserApplication.ForStaff(
            await references.NextRegistrationReferenceAsync(cancellationToken),
            applicationFormCode: null,
            role,
            request.FullName.Trim(),
            nic,
            email,
            FieldRules.NormalizeMobile(request.Mobile),
            licenceNumber,
            licenceClass,
            licenceExpiry,
            documents: [],
            now);

        var admin = await userManager.FindByIdAsync(adminId.ToString());
        var token = SecureToken.Generate();
        var lifetime = TimeSpan.FromDays(options.Value.Tokens.StaffActivationDays);
        application.ApproveStaff(adminId, admin?.FullName ?? "Fleet Administrator", SecureToken.Hash(token), now, lifetime);

        db.UserApplications.Add(application);
        audit.Record(AuditActions.StaffAccountCreated, AuditEntityTypes.UserApplication, application.Id.ToString(), adminId,
            $"{application.Reference}, role {ApiEnum.ToApiString(role)}, activation link sent");
        await db.SaveChangesAsync(cancellationToken);

        await emailSender.SendAsync(emails.StaffAccountCreated(email, application.FirstName, token), cancellationToken);

        return new CreateStaffUserResponse(
            application.Id, application.Reference, application.FullName, email, role, now + lifetime);
    }

    /// <summary>
    /// Moves a staff member to another staff role. The role lives in two places (Identity's UserRoles and the EER
    /// subtype table), so both change in one transaction. The person is signed out everywhere so their next sign-in
    /// carries the new role; the reason is kept in the audit log.
    /// </summary>
    public async Task<Result<UserSummaryResponse>> ChangeRoleAsync(
        Guid userId,
        ChangeUserRoleRequest request,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        if (userId == adminId)
        {
            return AuthErrors.CannotChangeOwnRole;
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AuthErrors.UserNotFound;
        }

        // Accounts have exactly one role (the UserRoles.UserId unique index enforces it).
        var current = (await userManager.GetRolesAsync(user)).FirstOrDefault() ?? string.Empty;
        if (!SwappableRoles.Contains(current))
        {
            return AuthErrors.RoleChangeNotAllowed(current);
        }

        ApiEnum.TryParse<ApplicantRole>(request.Role, out var targetRole);
        var target = targetRole.ToAuthRole();
        if (target == current)
        {
            return AuthErrors.RoleUnchanged;
        }

        var licenceNumber = target == AuthRoles.Driver ? request.LicenceNumber!.Trim().ToUpperInvariant() : null;
        if (licenceNumber is not null
            && await db.Drivers.AnyAsync(d => d.LicenceNumber == licenceNumber && d.UserId != userId, cancellationToken))
        {
            return AuthErrors.LicenceTaken;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Drop the old subtype row (DRIVER, MECHANIC…); the new one is added by RoleAssignment below.
        var oldRow = await FindSubtypeRowAsync(current, userId, cancellationToken);
        if (oldRow is not null)
        {
            db.Remove(oldRow);
        }

        var removed = await userManager.RemoveFromRoleAsync(user, current);
        if (!removed.Succeeded)
        {
            return IdentityErrorMapper.ToAuthError(removed);
        }

        var assigned = await roles.AssignAsync(user, target, NewSubtypeRow(target, userId, licenceNumber, request));
        if (!assigned.Succeeded)
        {
            return IdentityErrorMapper.ToAuthError(assigned);
        }

        // The access token still carries the old role for up to 15 minutes; ending the sessions stops a refresh.
        await sessions.RevokeAllForUserAsync(userId, cancellationToken);
        audit.RecordForUser(AuditActions.RoleChanged, userId, actorId: adminId, $"{current} → {target}: {request.Reason.Trim()}");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await users.GetUserAsync(userId, cancellationToken);
    }

    /// <summary>
    /// Emails the account a password reset link (Admin — User accounts / Row actions). Unlike "Forgot password",
    /// the administrator is told when no link could be sent, because they already know the account exists.
    /// </summary>
    public async Task<Result<PasswordResetSentResponse>> SendPasswordResetAsync(
        Guid userId,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AuthErrors.UserNotFound;
        }

        if (!user.IsActive || !user.EmailConfirmed || string.IsNullOrEmpty(user.Email))
        {
            return AuthErrors.PasswordResetNotPossible;
        }

        var token = await oneTimeTokens.IssueAsync(
            user.Id,
            OneTimeTokenPurpose.PasswordReset,
            TimeSpan.FromMinutes(options.Value.Tokens.PasswordResetMinutes),
            cancellationToken);
        audit.RecordForUser(AuditActions.PasswordResetRequested, user.Id, actorId: adminId, "Sent by a Fleet Administrator");
        await db.SaveChangesAsync(cancellationToken);

        var firstName = user.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? user.FullName;
        await emailSender.SendAsync(emails.ResetPassword(user.Email, firstName, token), cancellationToken);
        return new PasswordResetSentResponse(user.Email);
    }

    /// <summary>The account's row in its role's subtype table, if it has one.</summary>
    private async Task<object?> FindSubtypeRowAsync(string role, Guid userId, CancellationToken cancellationToken) => role switch
    {
        AuthRoles.Driver => await db.Drivers.SingleOrDefaultAsync(d => d.UserId == userId, cancellationToken),
        AuthRoles.Mechanic => await db.Mechanics.SingleOrDefaultAsync(m => m.UserId == userId, cancellationToken),
        AuthRoles.Coordinator => await db.OperationalCoordinators.SingleOrDefaultAsync(c => c.UserId == userId, cancellationToken),
        AuthRoles.Owner => await db.FleetOwners.SingleOrDefaultAsync(o => o.UserId == userId, cancellationToken),
        _ => null,
    };

    /// <summary>The subtype row for the new role; a driver row carries the licence from the request.</summary>
    private static object NewSubtypeRow(string role, Guid userId, string? licenceNumber, ChangeUserRoleRequest request) => role switch
    {
        AuthRoles.Driver => new Driver(
            userId,
            licenceNumber!,
            ApiEnum.TryParse<LicenceClass>(request.LicenceClass, out var licenceClass)
                ? licenceClass
                : throw new InvalidOperationException("The validator requires a licence class for drivers."),
            FieldRules.TryParseDate(request.LicenceExpiry, out var expiry) ? expiry : null),
        AuthRoles.Mechanic => new Mechanic(userId),
        AuthRoles.Coordinator => new OperationalCoordinator(userId),
        AuthRoles.Owner => new FleetOwner(userId),
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Not a swappable staff role."),
    };
}
