using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Application.Sessions;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Auditing;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Auth.Application.Users;

/// <summary>Body of PUT /api/auth/users/{id}/status.</summary>
internal sealed record SetUserStatusRequest(bool IsActive);

/// <summary>An account's state after an administrator changed it.</summary>
internal sealed record UserStatusResponse(Guid Id, string Email, string FullName, bool IsActive, DateTimeOffset? UpdatedAt);

/// <summary>
/// One account in GET /api/auth/users. <see cref="Role"/> is the account's single role
/// ("driver", "fleet-administrator"…), or null for an account without one.
/// </summary>
internal sealed record UserSummaryResponse(
    Guid Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string? Role,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSignInAt);

/// <summary>Filters of GET /api/auth/users.</summary>
internal sealed record UserListQuery(string? Search, string? Role, bool? IsActive, int Page, int PageSize);

/// <summary>
/// One AUDIT_LOG row, with the names the screens show: who did it (<see cref="UserFullName"/>,
/// null when nobody was signed in) and, for events about an account, whose account it was
/// (<see cref="SubjectUserId"/> / <see cref="SubjectName"/>). <see cref="Category"/> and
/// <see cref="Succeeded"/> are worked out from the action (see <see cref="AuditCategories"/>).
/// </summary>
internal sealed record AuditLogEntryResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string Category,
    bool Succeeded,
    string EntityType,
    string? EntityId,
    Guid? UserId,
    string? UserFullName,
    string? UserEmail,
    string? UserRole,
    Guid? SubjectUserId,
    string? SubjectName,
    string? Details,
    string? IpAddress);

/// <summary>
/// Filters of GET /api/auth/audit-log. <c>From</c>/<c>To</c> bound OccurredAt (inclusive),
/// <c>Category</c> is one of <see cref="AuditCategories.All"/>, <c>Result</c> is "success" or
/// "failed", and <c>Search</c> matches the action, details, record id, or the user's name or email.
/// </summary>
internal sealed record AuditLogQuery(
    Guid? UserId,
    string? Action,
    string? Category,
    string? Result,
    DateTimeOffset? From,
    DateTimeOffset? To,
    string? Search,
    int Page,
    int PageSize);

/// <summary>
/// Fleet Administrator tools: the user directory, deactivate / reactivate accounts (is_active)
/// and the audit log. The Fleet Owner may read the directory and the audit log.
/// </summary>
internal sealed class UserAdministrationService(
    AuthDbContext db,
    UserManager<ApplicationUser> userManager,
    SessionService sessions,
    AuditTrail audit)
{
    // API rule: lists default to 20 items, at most 100.
    private const int MaxPageSize = 100;

    /// <summary>Accounts sorted by name; filter by name/email text, role and active state.</summary>
    public async Task<PagedResponse<UserSummaryResponse>> ListUsersAsync(UserListQuery filter, CancellationToken cancellationToken)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var users = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim().ToLower();
            users = users.Where(u => u.FullName.ToLower().Contains(text) || u.Email!.ToLower().Contains(text));
        }

        if (filter.IsActive is { } isActive)
        {
            users = users.Where(u => u.IsActive == isActive);
        }

        if (!string.IsNullOrWhiteSpace(filter.Role))
        {
            var roleName = filter.Role.Trim().ToLowerInvariant();
            users = users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id
                && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == roleName)));
        }

        var total = await users.CountAsync(cancellationToken);
        var rows = await users
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Email)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var roles = await RolesOfAsync(rows.Select(u => u.Id), cancellationToken);
        var items = rows.Select(u => ToSummary(u, roles.GetValueOrDefault(u.Id))).ToList();
        return new PagedResponse<UserSummaryResponse>(items, page, pageSize, total);
    }

    public async Task<Result<UserSummaryResponse>> GetUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return AuthErrors.UserNotFound;
        }

        var roles = await RolesOfAsync([user.Id], cancellationToken);
        return ToSummary(user, roles.GetValueOrDefault(user.Id));
    }

    /// <summary>
    /// Deactivating also ends every session, so the person is signed out
    /// within one access-token lifetime (15 minutes) at most.
    /// </summary>
    public async Task<Result<UserStatusResponse>> SetActiveAsync(
        Guid userId,
        bool isActive,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        if (!isActive && userId == adminId)
        {
            return AuthErrors.CannotDeactivateSelf;
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AuthErrors.UserNotFound;
        }

        if (user.IsActive != isActive)
        {
            user.IsActive = isActive;
            if (!isActive)
            {
                await sessions.RevokeAllForUserAsync(user.Id, cancellationToken);
            }

            audit.RecordForUser(
                isActive ? AuditActions.AccountReactivated : AuditActions.AccountDeactivated, user.Id, actorId: adminId);

            // UpdatedAt is stamped by AuthDbContext because IsActive changed.
            await db.SaveChangesAsync(cancellationToken);
        }

        return new UserStatusResponse(user.Id, user.Email ?? string.Empty, user.FullName, user.IsActive, user.UpdatedAt);
    }

    /// <summary>Newest first, filtered by <paramref name="filter"/>.</summary>
    public async Task<PagedResponse<AuditLogEntryResponse>> ListAuditLogAsync(
        AuditLogQuery filter,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var query = db.AuditLog.AsNoTracking();
        if (filter.UserId is not null)
        {
            // Events done by the user, and events about their account (e.g. deactivated by an admin).
            var id = filter.UserId.Value.ToString();
            query = query.Where(a => a.UserId == filter.UserId || (a.EntityType == AuditEntityTypes.User && a.EntityId == id));
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var normalized = filter.Action.Trim().ToUpperInvariant();
            query = query.Where(a => a.Action == normalized);
        }

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            var actions = AuditCategories.ActionsIn(filter.Category.Trim().ToLowerInvariant()).ToList();
            query = query.Where(a => actions.Contains(a.Action));
        }

        if (!string.IsNullOrWhiteSpace(filter.Result))
        {
            var failures = AuditCategories.FailureActions.ToList();
            query = filter.Result.Trim().Equals("failed", StringComparison.OrdinalIgnoreCase)
                ? query.Where(a => failures.Contains(a.Action))
                : query.Where(a => !failures.Contains(a.Action));
        }

        if (filter.From is { } from)
        {
            query = query.Where(a => a.OccurredAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(a => a.OccurredAt <= to);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // Also matches the name or email of whoever did it.
            var text = filter.Search.Trim().ToLower();
            query = query.Where(a =>
                a.Action.ToLower().Contains(text)
                || (a.Details != null && a.Details.ToLower().Contains(text))
                || (a.EntityId != null && a.EntityId.ToLower().Contains(text))
                || db.Users.Any(u => u.Id == a.UserId
                    && (u.FullName.ToLower().Contains(text) || u.Email!.ToLower().Contains(text))));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.OccurredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = await ToResponsesAsync(rows, cancellationToken);
        return new PagedResponse<AuditLogEntryResponse>(items, page, pageSize, total);
    }

    public async Task<Result<AuditLogEntryResponse>> GetAuditEntryAsync(Guid id, CancellationToken cancellationToken)
    {
        var entry = await db.AuditLog.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (entry is null)
        {
            return AuthErrors.AuditEntryNotFound;
        }

        return (await ToResponsesAsync([entry], cancellationToken))[0];
    }

    /// <summary>Adds the names and roles of the people involved, with one query for all rows.</summary>
    private async Task<List<AuditLogEntryResponse>> ToResponsesAsync(
        IReadOnlyList<AuditLogEntry> rows,
        CancellationToken cancellationToken)
    {
        // Events about an account store that account's id as the entity id.
        static Guid? SubjectOf(AuditLogEntry a) =>
            a.EntityType == AuditEntityTypes.User && Guid.TryParse(a.EntityId, out var id) ? id : null;

        var ids = rows.Select(a => a.UserId).Concat(rows.Select(SubjectOf))
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var people = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id, cancellationToken);
        var roles = await RolesOfAsync(ids, cancellationToken);

        return rows.Select(a =>
        {
            var actor = a.UserId is { } actorId ? people.GetValueOrDefault(actorId) : null;
            var subjectId = SubjectOf(a);
            var subject = subjectId is { } sid ? people.GetValueOrDefault(sid) : null;
            return new AuditLogEntryResponse(
                a.Id,
                a.OccurredAt,
                a.Action,
                AuditCategories.Of(a.Action),
                !AuditCategories.IsFailure(a.Action),
                a.EntityType,
                a.EntityId,
                a.UserId,
                actor?.FullName,
                actor?.Email,
                a.UserId is { } rid ? roles.GetValueOrDefault(rid) : null,
                subjectId,
                subject?.FullName,
                a.Details,
                a.IpAddress);
        }).ToList();
    }

    /// <summary>Each account's role name (accounts have exactly one; the API enforces it).</summary>
    private async Task<Dictionary<Guid, string>> RolesOfAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        var pairs = await db.UserRoles.AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken);

        return pairs
            .Where(p => p.Name is not null)
            .GroupBy(p => p.UserId)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Name!).OrderBy(n => n).First());
    }

    private static UserSummaryResponse ToSummary(ApplicationUser u, string? role) =>
        new(u.Id, u.FullName, u.Email ?? string.Empty, u.PhoneNumber, role, u.IsActive, u.CreatedAt, u.LastSignInAt);
}
