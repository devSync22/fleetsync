using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Auditing;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Auth.Application.Profile;

/// <summary>
/// One sign-in or password event on the signed-in user's own account, for the profile's "Sign-in activity" card.
/// <see cref="Action"/> is the audit log's action name: LOGIN, LOGIN_FAILED, PASSWORD_CHANGED or PASSWORD_RESET.
/// </summary>
internal sealed record MySecurityEventResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string? Details,
    string? IpAddress);

/// <summary>
/// Response of GET /api/auth/profile: the signed-in user's own account as the Profile &amp; settings page shows it.
/// Only what the Auth module stores (DI-49: no employee ID; office phone and address are not collected).
/// <see cref="PasswordChangedAt"/> is the latest password change or reset; null if the first password was never changed.
/// </summary>
internal sealed record MyProfileResponse(
    Guid Id,
    string FullName,
    string Email,
    string? Phone,
    string? Role,
    DateTimeOffset MemberSince,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset? PasswordChangedAt,
    IReadOnlyList<MySecurityEventResponse> RecentSecurityEvents);

/// <summary>
/// Read-only view of the signed-in user's own account. Any role may call it, but it only ever reads the caller's
/// own row and own audit events (the user id comes from the token, never from the request).
/// Detail changes still go through profile change requests (an administrator approves them).
/// </summary>
internal sealed class MyProfileService(AuthDbContext db, UserManager<ApplicationUser> userManager)
{
    /// <summary>How many recent sign-in / password events the profile shows.</summary>
    internal const int RecentEventCount = 5;

    /// <summary>Audit actions that belong on the user's own security card (never admin actions on other accounts).</summary>
    private static readonly string[] SecurityActions =
    [
        AuditActions.Login,
        AuditActions.LoginFailed,
        AuditActions.PasswordChanged,
        AuditActions.PasswordReset,
    ];

    /// <summary>Actions that set a new password, used for "password last changed".</summary>
    private static readonly string[] PasswordActions = [AuditActions.PasswordChanged, AuditActions.PasswordReset];

    /// <summary>The caller's profile, or null when the account no longer exists (the endpoint answers 401).</summary>
    public async Task<MyProfileResponse?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        // Account events are recorded with entity type "User" and the account's id (AuditTrail.RecordForUser),
        // so this matches only events about this account, whoever triggered them.
        var subjectId = userId.ToString();
        var accountEvents = db.AuditLog.AsNoTracking()
            .Where(e => e.EntityType == AuditEntityTypes.User && e.EntityId == subjectId);

        var recent = await accountEvents
            .Where(e => SecurityActions.Contains(e.Action))
            .OrderByDescending(e => e.OccurredAt)
            .Take(RecentEventCount)
            .Select(e => new MySecurityEventResponse(e.Id, e.OccurredAt, e.Action, e.Details, e.IpAddress))
            .ToListAsync(cancellationToken);

        var passwordChangedAt = await accountEvents
            .Where(e => PasswordActions.Contains(e.Action))
            .MaxAsync(e => (DateTimeOffset?)e.OccurredAt, cancellationToken);

        // Every account has exactly one role (DI-49); take the first by name to stay stable if that ever changes.
        var role = (await userManager.GetRolesAsync(user)).Order().FirstOrDefault();

        return new MyProfileResponse(
            user.Id,
            user.FullName,
            user.Email ?? string.Empty,
            user.PhoneNumber,
            role,
            user.CreatedAt,
            user.LastSignInAt,
            passwordChangedAt,
            recent);
    }
}
