using System.Security.Claims;
using FleetSync.Application.Security;
using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Application.Users;
using FleetSync.Modules.Auth.Domain.Applications;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Auth.Endpoints;

/// <summary>
/// Fleet Administrator account management added in KAN-233: create a staff account, change a staff role, send a
/// password reset link, the Drivers and Customer companies tabs, and the admin dashboard.
/// Changes are Fleet Administrator only (DI-01, DI-02); the read-only lists also open to the Fleet Owner.
/// </summary>
internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this RouteGroupBuilder group)
    {
        // ---- Manage User Accounts (changes: Fleet Administrator only) ----
        group.MapPost("/users", CreateStaffUserAsync)
            .WithName("CreateStaffUser")
            .WithSummary("Create a staff account: the person is emailed an activation link to choose their password")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator)
            .WithValidation<CreateStaffUserRequest>();

        group.MapPut("/users/{id:guid}/role", ChangeRoleAsync)
            .WithName("ChangeUserRole")
            .WithSummary("Move a staff member to another staff role (reason required; their sessions end)")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator)
            .WithValidation<ChangeUserRoleRequest>();

        group.MapPost("/users/{id:guid}/password-reset", SendPasswordResetAsync)
            .WithName("SendUserPasswordReset")
            .WithSummary("Email the account a password reset link")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        // ---- Manage Drivers / Manage Customer Companies (reads: also the read-only Fleet Owner) ----
        group.MapGet("/drivers", ListDriversAsync)
            .WithName("ListDrivers")
            .WithSummary("Driver accounts with their licence (filter by search, licenceClass, licenceStatus, isActive)")
            .RequireAuthorization(AuthPolicies.UserDirectoryReader);

        group.MapGet("/customer-companies", ListCompaniesAsync)
            .WithName("ListCustomerCompanies")
            .WithSummary("Customer companies with their contacts (filter by search and status)")
            .RequireAuthorization(AuthPolicies.UserDirectoryReader);

        group.MapPut("/customer-companies/{id:guid}/status", SetCompanyStatusAsync)
            .WithName("SetCustomerCompanyStatus")
            .WithSummary("Deactivate or reactivate every contact of a company")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        // ---- Admin dashboard ----
        group.MapGet("/admin-dashboard", GetDashboardAsync)
            .WithName("GetAdminDashboard")
            .WithSummary("Fleet Administrator dashboard: account counts, pending applications and changes, recent audit events")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);
    }

    private static async Task<Results<Created<CreateStaffUserResponse>, ProblemHttpResult>> CreateStaffUserAsync(
        CreateStaffUserRequest request,
        ClaimsPrincipal user,
        StaffAccountService accounts,
        CancellationToken cancellationToken)
    {
        var result = await accounts.CreateAsync(request, user.GetUserId(), cancellationToken);
        // The account appears once the person activates it; until then the approved application represents it.
        return result.IsSuccess
            ? TypedResults.Created($"/api/auth/applications/{result.Value.ApplicationId}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<UserSummaryResponse>, ProblemHttpResult>> ChangeRoleAsync(
        Guid id,
        ChangeUserRoleRequest request,
        ClaimsPrincipal user,
        StaffAccountService accounts,
        CancellationToken cancellationToken)
    {
        var result = await accounts.ChangeRoleAsync(id, request, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<PasswordResetSentResponse>, ProblemHttpResult>> SendPasswordResetAsync(
        Guid id,
        ClaimsPrincipal user,
        StaffAccountService accounts,
        CancellationToken cancellationToken)
    {
        var result = await accounts.SendPasswordResetAsync(id, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DriverListResponse>, ValidationProblem>> ListDriversAsync(
        AdminDirectoryService directory,
        CancellationToken cancellationToken,
        string? search = null,
        string? licenceClass = null,
        string? licenceStatus = null,
        bool? isActive = null,
        int page = 1,
        int pageSize = 20)
    {
        // Unknown filter values are a client mistake: say which values are allowed.
        var errors = new Dictionary<string, string[]>();
        LicenceClass? classFilter = null;
        if (licenceClass is not null)
        {
            if (ApiEnum.TryParse<LicenceClass>(licenceClass, out var parsed))
            {
                classFilter = parsed;
            }
            else
            {
                errors["licenceClass"] = [$"Use one of: {ApiEnum.Options<LicenceClass>()}."];
            }
        }

        if (licenceStatus is not null && !LicenceStatuses.All.Contains(licenceStatus.Trim().ToLowerInvariant()))
        {
            errors["licenceStatus"] = [$"Use one of: {string.Join(", ", LicenceStatuses.All)}."];
        }

        if (errors.Count > 0)
        {
            return EndpointHelpers.ToValidationProblem(errors);
        }

        var filter = new DriverListQuery(search, classFilter, licenceStatus, isActive, page, pageSize);
        return TypedResults.Ok(await directory.ListDriversAsync(filter, cancellationToken));
    }

    private static async Task<Results<Ok<PagedResponse<CompanySummaryResponse>>, ValidationProblem>> ListCompaniesAsync(
        AdminDirectoryService directory,
        CancellationToken cancellationToken,
        string? search = null,
        string? status = null,
        int page = 1,
        int pageSize = 20)
    {
        if (status is not null && status.Trim().ToLowerInvariant() is not ("active" or "inactive"))
        {
            return EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
            {
                ["status"] = ["Use one of: active, inactive."],
            });
        }

        return TypedResults.Ok(await directory.ListCompaniesAsync(new CompanyListQuery(search, status, page, pageSize), cancellationToken));
    }

    private static async Task<Results<Ok<CompanySummaryResponse>, ProblemHttpResult>> SetCompanyStatusAsync(
        Guid id,
        SetCompanyStatusRequest request,
        ClaimsPrincipal user,
        AdminDirectoryService directory,
        CancellationToken cancellationToken)
    {
        var result = await directory.SetCompanyActiveAsync(id, request.IsActive, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Ok<AdminDashboardResponse>> GetDashboardAsync(
        AdminDirectoryService directory,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await directory.GetDashboardAsync(cancellationToken));
}
