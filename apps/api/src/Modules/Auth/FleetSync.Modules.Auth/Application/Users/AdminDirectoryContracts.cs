using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.ProfileChanges;

namespace FleetSync.Modules.Auth.Application.Users;

// ---- Drivers tab (Admin — User accounts / Drivers, 65:1185) ---------------------------------------------------------

/// <summary>
/// Where a driver's licence stands today (Sri Lanka): "valid", "expiring" (within
/// <see cref="AdminDirectoryService.LicenceWarningDays"/> days), "expired", or "missing" when no expiry is recorded
/// (the coordinator can't assign such a driver either: StaffDirectory treats a missing expiry as not valid).
/// </summary>
internal static class LicenceStatuses
{
    public const string Valid = "valid";
    public const string Expiring = "expiring";
    public const string Expired = "expired";
    public const string Missing = "missing";

    public static readonly IReadOnlyList<string> All = [Valid, Expiring, Expired, Missing];
}

/// <summary>One driver account with its licence (DRIVER subtype row).</summary>
internal sealed record DriverSummaryResponse(
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    string LicenceNumber,
    LicenceClass LicenceClass,
    DateOnly? LicenceExpiry,
    string LicenceStatus,
    // Days until the licence expires (negative once expired); null when no expiry is recorded.
    int? ExpiresInDays,
    DateTimeOffset? LastSignInAt);

/// <summary>Filters of GET /api/auth/drivers.</summary>
internal sealed record DriverListQuery(
    string? Search,
    LicenceClass? LicenceClass,
    string? LicenceStatus,
    bool? IsActive,
    int Page,
    int PageSize);

/// <summary>
/// The page of drivers plus the "needs attention" list the tab shows above it: active drivers whose licence is
/// expired, expiring soon or missing, soonest first (whatever the filters).
/// </summary>
internal sealed record DriverListResponse(
    IReadOnlyList<DriverSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<DriverSummaryResponse> Attention);

// ---- Customer companies tab (Admin — User accounts / Customer companies, 69:1216) -----------------------------------

/// <summary>A company's contact person (CUSTOMER account).</summary>
internal sealed record CompanyContactResponse(Guid UserId, string FullName, string Email, string? PhoneNumber, bool IsActive);

/// <summary>
/// One CUSTOMER_COMPANY. <see cref="Status"/> is "active" while at least one contact can sign in, otherwise
/// "inactive". <see cref="PrimaryContact"/> is the earliest contact (who registered the company).
/// </summary>
internal sealed record CompanySummaryResponse(
    Guid Id,
    string CompanyName,
    string BusinessRegistrationNo,
    string BillingAddress,
    DateTimeOffset CreatedAt,
    string Status,
    int ContactCount,
    int ActiveContactCount,
    CompanyContactResponse? PrimaryContact);

/// <summary>Filters of GET /api/auth/customer-companies; <c>Status</c> is "active" or "inactive".</summary>
internal sealed record CompanyListQuery(string? Search, string? Status, int Page, int PageSize);

/// <summary>Body of PUT /api/auth/customer-companies/{id}/status.</summary>
internal sealed record SetCompanyStatusRequest(bool IsActive);

// ---- Admin dashboard (Admin — Dashboard, 37:478) ---------------------------------------------------------------------

/// <summary>Accounts per role; <see cref="Active"/> counts only those that can sign in.</summary>
internal sealed record RoleCountResponse(string Role, int Total, int Active);

/// <summary>A pending profile change, as the dashboard's "Change requests" card lists it.</summary>
internal sealed record DashboardChangeRequestResponse(
    Guid Id,
    Guid UserId,
    string FullName,
    string? Role,
    ProfileField Field,
    DateTimeOffset RequestedAt);

/// <summary>
/// Everything on the Fleet Administrator's dashboard, from the Auth module's own tables (accounts, applications,
/// change requests, audit log), so no other module is involved. Lists hold the oldest pending items first (the ones
/// waiting longest) and the newest audit events first; each list is capped at
/// <see cref="AdminDirectoryService.DashboardListSize"/> items, with the full counts alongside.
/// </summary>
internal sealed record AdminDashboardResponse(
    int ActiveUsers,
    int DeactivatedUsers,
    IReadOnlyList<RoleCountResponse> UsersByRole,
    int PendingApplicationCount,
    DateTimeOffset? OldestPendingApplicationAt,
    IReadOnlyList<ApplicationSummaryResponse> PendingApplications,
    int PendingChangeRequestCount,
    IReadOnlyList<DashboardChangeRequestResponse> PendingChangeRequests,
    int AuditEventsToday,
    DateTimeOffset? LastAuditEventAt,
    IReadOnlyList<AuditLogEntryResponse> RecentAudit);
