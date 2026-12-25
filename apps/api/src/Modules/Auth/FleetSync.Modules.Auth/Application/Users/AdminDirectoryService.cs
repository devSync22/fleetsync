using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Application.Sessions;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Auditing;
using FleetSync.Modules.Auth.Domain.ProfileChanges;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Auth.Application.Users;

/// <summary>
/// Read models for the Fleet Administrator screens that only need the Auth module's tables (KAN-233):
/// the Drivers tab, the Customer companies tab (with deactivating or reactivating a whole company) and the dashboard.
/// Trip figures (trips this month, on trip now) and payment balances live in other modules and are not shown here.
/// </summary>
internal sealed class AdminDirectoryService(
    AuthDbContext db,
    SessionService sessions,
    UserAdministrationService users,
    AuditTrail audit,
    TimeProvider clock)
{
    /// <summary>A licence that expires within this many days is flagged "expiring".</summary>
    public const int LicenceWarningDays = 30;

    /// <summary>How many items each dashboard list shows.</summary>
    public const int DashboardListSize = 5;

    private const int MaxPageSize = 100;

    // ---- Drivers --------------------------------------------------------------------------------------------------

    /// <summary>Driver accounts with their licence, sorted by name, plus the active drivers whose licence needs attention.</summary>
    public async Task<DriverListResponse> ListDriversAsync(DriverListQuery filter, CancellationToken cancellationToken)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var today = LocalTime.Today(clock);
        var warnUntil = today.AddDays(LicenceWarningDays);

        // Every driver account joined to its DRIVER row (the role and the row are created together).
        var drivers = db.Drivers.AsNoTracking()
            .Join(db.Users, d => d.UserId, u => u.Id, (d, u) => new { Driver = d, User = u });

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim().ToLower();
            var digits = new string(text.Where(char.IsDigit).ToArray());
            drivers = drivers.Where(x =>
                x.User.FullName.ToLower().Contains(text)
                || x.User.Email!.ToLower().Contains(text)
                || x.Driver.LicenceNumber.ToLower().Contains(text)
                || (digits.Length > 0 && x.User.PhoneNumber != null && x.User.PhoneNumber.Contains(digits)));
        }

        if (filter.LicenceClass is { } licenceClass)
        {
            drivers = drivers.Where(x => x.Driver.LicenceClass == licenceClass);
        }

        if (filter.IsActive is { } isActive)
        {
            drivers = drivers.Where(x => x.User.IsActive == isActive);
        }

        // The licence status filter, translated into date ranges so the database does the work.
        drivers = filter.LicenceStatus?.Trim().ToLowerInvariant() switch
        {
            LicenceStatuses.Missing => drivers.Where(x => x.Driver.LicenceExpiry == null),
            LicenceStatuses.Expired => drivers.Where(x => x.Driver.LicenceExpiry < today),
            LicenceStatuses.Expiring => drivers.Where(x => x.Driver.LicenceExpiry >= today && x.Driver.LicenceExpiry <= warnUntil),
            LicenceStatuses.Valid => drivers.Where(x => x.Driver.LicenceExpiry > warnUntil),
            _ => drivers,
        };

        var total = await drivers.CountAsync(cancellationToken);
        var rows = await drivers
            .OrderBy(x => x.User.FullName)
            .ThenBy(x => x.User.Email)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        // Active drivers who can't be (or soon can't be) assigned: missing, expired or expiring licence.
        var attention = await db.Drivers.AsNoTracking()
            .Join(db.Users, d => d.UserId, u => u.Id, (d, u) => new { Driver = d, User = u })
            .Where(x => x.User.IsActive && (x.Driver.LicenceExpiry == null || x.Driver.LicenceExpiry <= warnUntil))
            // Missing expiry first (it blocks assignment outright), then the soonest expiry.
            .OrderBy(x => x.Driver.LicenceExpiry != null)
            .ThenBy(x => x.Driver.LicenceExpiry)
            .Take(DashboardListSize * 2)
            .ToListAsync(cancellationToken);

        return new DriverListResponse(
            rows.Select(x => ToDriver(x.Driver, x.User, today)).ToList(),
            page,
            pageSize,
            total,
            attention.Select(x => ToDriver(x.Driver, x.User, today)).ToList());
    }

    private static DriverSummaryResponse ToDriver(Domain.Roles.Driver d, ApplicationUser u, DateOnly today)
    {
        int? daysLeft = d.LicenceExpiry is { } expiry ? expiry.DayNumber - today.DayNumber : null;
        var status = daysLeft switch
        {
            null => LicenceStatuses.Missing,
            < 0 => LicenceStatuses.Expired,
            <= LicenceWarningDays => LicenceStatuses.Expiring,
            _ => LicenceStatuses.Valid,
        };

        return new DriverSummaryResponse(
            u.Id, u.FullName, u.Email ?? string.Empty, u.PhoneNumber, u.IsActive,
            d.LicenceNumber, d.LicenceClass, d.LicenceExpiry, status, daysLeft, u.LastSignInAt);
    }

    // ---- Customer companies ---------------------------------------------------------------------------------------

    /// <summary>Customer companies sorted by name, each with its contacts' counts and first contact.</summary>
    public async Task<PagedResponse<CompanySummaryResponse>> ListCompaniesAsync(CompanyListQuery filter, CancellationToken cancellationToken)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var companies = db.CustomerCompanies.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim().ToLower();
            companies = companies.Where(c =>
                c.CompanyName.ToLower().Contains(text)
                || c.BusinessRegistrationNo.ToLower().Contains(text)
                // Also finds a company by its contact's name or email.
                || db.Customers.Any(cu => cu.CompanyId == c.Id
                    && db.Users.Any(u => u.Id == cu.UserId
                        && (u.FullName.ToLower().Contains(text) || u.Email!.ToLower().Contains(text)))));
        }

        // "active" = at least one contact can sign in.
        var status = filter.Status?.Trim().ToLowerInvariant();
        if (status is "active" or "inactive")
        {
            var wantActive = status == "active";
            companies = companies.Where(c =>
                db.Customers.Any(cu => cu.CompanyId == c.Id && db.Users.Any(u => u.Id == cu.UserId && u.IsActive)) == wantActive);
        }

        var total = await companies.CountAsync(cancellationToken);
        var rows = await companies
            .OrderBy(c => c.CompanyName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var contacts = await ContactsOfAsync(rows.Select(c => c.Id).ToList(), cancellationToken);
        var items = rows.Select(c => ToCompany(c, contacts.GetValueOrDefault(c.Id) ?? [])).ToList();
        return new PagedResponse<CompanySummaryResponse>(items, page, pageSize, total);
    }

    /// <summary>
    /// Deactivates or reactivates every contact of a company at once (one audit row per account, naming the company).
    /// Deactivating also ends their sessions, exactly like deactivating one account.
    /// </summary>
    public async Task<Result<CompanySummaryResponse>> SetCompanyActiveAsync(
        Guid companyId,
        bool isActive,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var company = await db.CustomerCompanies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken);
        if (company is null)
        {
            return AuthErrors.CompanyNotFound;
        }

        var contactIds = db.Customers.Where(cu => cu.CompanyId == companyId).Select(cu => cu.UserId);
        var accounts = await db.Users.Where(u => contactIds.Contains(u.Id) && u.IsActive != isActive).ToListAsync(cancellationToken);

        foreach (var account in accounts)
        {
            account.IsActive = isActive;
            if (!isActive)
            {
                await sessions.RevokeAllForUserAsync(account.Id, cancellationToken);
            }

            audit.RecordForUser(
                isActive ? AuditActions.AccountReactivated : AuditActions.AccountDeactivated,
                account.Id,
                actorId: adminId,
                $"Company {company.CompanyName} {(isActive ? "reactivated" : "deactivated")}");
        }

        await db.SaveChangesAsync(cancellationToken);

        var contacts = await ContactsOfAsync([companyId], cancellationToken);
        return ToCompany(company, contacts.GetValueOrDefault(companyId) ?? []);
    }

    /// <summary>Each company's contacts, earliest account first, with one query for all companies.</summary>
    private async Task<Dictionary<Guid, List<(CompanyContactResponse Contact, DateTimeOffset CreatedAt)>>> ContactsOfAsync(
        IReadOnlyList<Guid> companyIds,
        CancellationToken cancellationToken)
    {
        var rows = await db.Customers.AsNoTracking()
            .Where(cu => cu.CompanyId != null && companyIds.Contains(cu.CompanyId.Value))
            .Join(db.Users, cu => cu.UserId, u => u.Id, (cu, u) => new
            {
                CompanyId = cu.CompanyId!.Value,
                u.Id,
                u.FullName,
                u.Email,
                u.PhoneNumber,
                u.IsActive,
                u.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.CompanyId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(r => r.CreatedAt)
                    .Select(r => (new CompanyContactResponse(r.Id, r.FullName, r.Email ?? string.Empty, r.PhoneNumber, r.IsActive), r.CreatedAt))
                    .ToList());
    }

    private static CompanySummaryResponse ToCompany(
        Domain.Roles.CustomerCompany c,
        List<(CompanyContactResponse Contact, DateTimeOffset CreatedAt)> contacts)
    {
        var active = contacts.Count(x => x.Contact.IsActive);
        return new CompanySummaryResponse(
            c.Id,
            c.CompanyName,
            c.BusinessRegistrationNo,
            c.BillingAddress,
            c.CreatedAt,
            active > 0 ? "active" : "inactive",
            contacts.Count,
            active,
            contacts.Count > 0 ? contacts[0].Contact : null);
    }

    // ---- Dashboard ------------------------------------------------------------------------------------------------

    public async Task<AdminDashboardResponse> GetDashboardAsync(CancellationToken cancellationToken)
    {
        var activeUsers = await db.Users.CountAsync(u => u.IsActive, cancellationToken);
        var deactivatedUsers = await db.Users.CountAsync(u => !u.IsActive, cancellationToken);

        // Accounts per role, total and active.
        var roleRows = await db.UserRoles.AsNoTracking()
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
            .Join(db.Users, x => x.UserId, u => u.Id, (x, u) => new { x.Name, u.IsActive })
            .GroupBy(x => x.Name)
            .Select(g => new { Role = g.Key, Total = g.Count(), Active = g.Count(x => x.IsActive) })
            .ToListAsync(cancellationToken);
        var usersByRole = roleRows
            .Where(r => r.Role != null)
            .OrderBy(r => r.Role)
            .Select(r => new RoleCountResponse(r.Role!, r.Total, r.Active))
            .ToList();

        // Applications waiting for a decision, oldest first.
        var pending = db.UserApplications.AsNoTracking().Where(a => a.Status == ApplicationStatus.Pending);
        var pendingCount = await pending.CountAsync(cancellationToken);
        var pendingApplications = await pending
            .OrderBy(a => a.SubmittedAt)
            .Take(DashboardListSize)
            .Select(a => new ApplicationSummaryResponse(
                a.Id, a.Reference, a.FullName, a.Email, a.RequestedRole, a.Status, a.EmailVerifiedAt != null, a.SubmittedAt))
            .ToListAsync(cancellationToken);
        var oldestPending = pendingApplications.Count > 0 ? pendingApplications[0].SubmittedAt : (DateTimeOffset?)null;

        // Profile change requests waiting for a decision, oldest first, with who asked.
        var changes = db.ProfileChangeRequests.AsNoTracking().Where(r => r.Status == ProfileChangeStatus.Pending);
        var changeCount = await changes.CountAsync(cancellationToken);
        var changeRows = await changes
            .OrderBy(r => r.RequestedAt)
            .Take(DashboardListSize)
            .Join(db.Users, r => r.UserId, u => u.Id, (r, u) => new { r.Id, r.UserId, u.FullName, r.Field, r.RequestedAt })
            .ToListAsync(cancellationToken);
        var changeRoles = await RoleOfEachAsync(changeRows.Select(r => r.UserId).ToList(), cancellationToken);
        var pendingChanges = changeRows
            .Select(r => new DashboardChangeRequestResponse(r.Id, r.UserId, r.FullName, changeRoles.GetValueOrDefault(r.UserId), r.Field, r.RequestedAt))
            .ToList();

        // Audit activity: events since midnight in Sri Lanka, and the latest few with names.
        var startOfToday = LocalTime.StartOf(LocalTime.Today(clock));
        var auditToday = await db.AuditLog.CountAsync(a => a.OccurredAt >= startOfToday, cancellationToken);
        var recent = await users.ListAuditLogAsync(
            new AuditLogQuery(null, null, null, null, null, null, null, Page: 1, PageSize: DashboardListSize),
            cancellationToken);
        var lastAudit = recent.Items.Count > 0 ? recent.Items[0].OccurredAt : (DateTimeOffset?)null;

        return new AdminDashboardResponse(
            activeUsers,
            deactivatedUsers,
            usersByRole,
            pendingCount,
            oldestPending,
            pendingApplications,
            changeCount,
            pendingChanges,
            auditToday,
            lastAudit,
            recent.Items);
    }

    /// <summary>Each account's role name (accounts have exactly one).</summary>
    private async Task<Dictionary<Guid, string>> RoleOfEachAsync(IReadOnlyList<Guid> userIds, CancellationToken cancellationToken)
    {
        var pairs = await db.UserRoles.AsNoTracking()
            .Where(ur => userIds.Contains(ur.UserId))
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken);
        return pairs.Where(p => p.Name != null).GroupBy(p => p.UserId).ToDictionary(g => g.Key, g => g.First().Name!);
    }
}
