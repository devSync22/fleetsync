using System.Security.Claims;
using FleetSync.Application.Security;
using FleetSync.Modules.Auth.Application.Applications;
using FleetSync.Modules.Auth.Application.Common;
using FleetSync.Modules.Auth.Application.Profile;
using FleetSync.Modules.Auth.Application.ProfileChanges;
using FleetSync.Modules.Auth.Application.Users;
using FleetSync.Modules.Auth.Domain.Auditing;
using FleetSync.Modules.Auth.Domain.ProfileChanges;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Auth.Endpoints;

/// <summary>
/// The signed-in user's own profile (read-only), PROFILE_CHANGE_REQUEST (signed-in users ask, Fleet Administrators review),
/// the user directory, account activation status (is_active) and the audit log.
/// </summary>
internal static class ProfileAndUserEndpoints
{
    public static void MapProfileAndUserEndpoints(this RouteGroupBuilder group)
    {
        // Any signed-in user reads their own account; the id comes from the token, so nobody can read someone else's.
        group.MapGet("/profile", GetMyProfileAsync)
            .WithName("GetMyProfile")
            .WithSummary("The signed-in user's own profile: details, member since, last sign-in and recent security events")
            .RequireAuthorization();

        var changes = group.MapGroup("/profile-change-requests");

        changes.MapPost("/", RequestChangeAsync)
            .WithName("RequestProfileChange")
            .WithSummary("Ask to change one account detail (needs a Fleet Administrator's approval)")
            .WithValidation<CreateProfileChangeRequest>()
            .RequireAuthorization();

        changes.MapGet("/mine", ListMineAsync)
            .WithName("ListMyProfileChanges")
            .WithSummary("The signed-in user's profile change requests")
            .RequireAuthorization();

        changes.MapGet("/", ListAsync)
            .WithName("ListProfileChanges")
            .WithSummary("Review list, oldest first (filter by status)")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        changes.MapPost("/{id:guid}/approve", ApproveAsync)
            .WithName("ApproveProfileChange")
            .WithSummary("Approve and apply the change")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        changes.MapPost("/{id:guid}/reject", RejectAsync)
            .WithName("RejectProfileChange")
            .WithSummary("Reject with a reason the user will see")
            .WithValidation<RejectProfileChangeRequest>()
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        group.MapGet("/users", ListUsersAsync)
            .WithName("ListUsers")
            .WithSummary("Accounts sorted by name (filter by search text, role and isActive)")
            // GET only, so the read-only Fleet Owner may use it too.
            .RequireAuthorization(AuthPolicies.UserDirectoryReader);

        group.MapGet("/users/{id:guid}", GetUserAsync)
            .WithName("GetUser")
            .WithSummary("One account with its role and active state")
            .RequireAuthorization(AuthPolicies.UserDirectoryReader);

        group.MapPut("/users/{id:guid}/status", SetStatusAsync)
            .WithName("SetUserStatus")
            .WithSummary("Deactivate or reactivate an account (deactivating ends its sessions)")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        group.MapGet("/audit-log", ListAuditLogAsync)
            .WithName("ListAuditLog")
            .WithSummary("Security events, newest first (filter by userId, action, category, result, from/to and search)")
            // GET only, so the read-only Fleet Owner may use it too.
            .RequireAuthorization(AuthPolicies.AuditTrailReader);

        group.MapGet("/audit-log/{id:guid}", GetAuditEntryAsync)
            .WithName("GetAuditEntry")
            .WithSummary("One audit event with the names of the people involved")
            .RequireAuthorization(AuthPolicies.AuditTrailReader);
    }

    private static async Task<Results<Ok<MyProfileResponse>, UnauthorizedHttpResult>> GetMyProfileAsync(
        ClaimsPrincipal user,
        MyProfileService profiles,
        CancellationToken cancellationToken)
    {
        // A valid token for an account that was since removed gets 401, like GET /api/auth/me.
        var profile = await profiles.GetAsync(user.GetUserId(), cancellationToken);
        return profile is null ? TypedResults.Unauthorized() : TypedResults.Ok(profile);
    }

    private static async Task<Results<Created<ProfileChangeResponse>, ProblemHttpResult>> RequestChangeAsync(
        CreateProfileChangeRequest request,
        ClaimsPrincipal user,
        ProfileChangeService changes,
        CancellationToken cancellationToken)
    {
        var result = await changes.RequestAsync(user.GetUserId(), request, cancellationToken);
        return result.IsSuccess ? TypedResults.Created((string?)null, result.Value) : result.Error.ToProblem();
    }

    private static async Task<Ok<IReadOnlyList<ProfileChangeResponse>>> ListMineAsync(
        ClaimsPrincipal user,
        ProfileChangeService changes,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await changes.ListMineAsync(user.GetUserId(), cancellationToken));

    private static async Task<Results<Ok<PagedResponse<ProfileChangeResponse>>, ValidationProblem>> ListAsync(
        ProfileChangeService changes,
        CancellationToken cancellationToken,
        string? status = null,
        int page = 1,
        int pageSize = 20)
    {
        ProfileChangeStatus? filter = null;
        if (status is not null)
        {
            if (!ApiEnum.TryParse<ProfileChangeStatus>(status, out var parsed))
            {
                return EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                {
                    ["status"] = [$"Use one of: {ApiEnum.Options<ProfileChangeStatus>()}."],
                });
            }

            filter = parsed;
        }

        return TypedResults.Ok(await changes.ListAsync(filter, page, pageSize, cancellationToken));
    }

    private static async Task<Results<Ok<ProfileChangeResponse>, ProblemHttpResult>> ApproveAsync(
        Guid id,
        ClaimsPrincipal user,
        ProfileChangeService changes,
        CancellationToken cancellationToken)
    {
        var result = await changes.ApproveAsync(id, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<ProfileChangeResponse>, ProblemHttpResult>> RejectAsync(
        Guid id,
        RejectProfileChangeRequest request,
        ClaimsPrincipal user,
        ProfileChangeService changes,
        CancellationToken cancellationToken)
    {
        var result = await changes.RejectAsync(id, user.GetUserId(), request, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<UserStatusResponse>, ProblemHttpResult>> SetStatusAsync(
        Guid id,
        SetUserStatusRequest request,
        ClaimsPrincipal user,
        UserAdministrationService users,
        CancellationToken cancellationToken)
    {
        var result = await users.SetActiveAsync(id, request.IsActive, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Ok<PagedResponse<UserSummaryResponse>>> ListUsersAsync(
        UserAdministrationService users,
        CancellationToken cancellationToken,
        string? search = null,
        string? role = null,
        bool? isActive = null,
        int page = 1,
        int pageSize = 20) =>
        TypedResults.Ok(await users.ListUsersAsync(new UserListQuery(search, role, isActive, page, pageSize), cancellationToken));

    private static async Task<Results<Ok<UserSummaryResponse>, ProblemHttpResult>> GetUserAsync(
        Guid id,
        UserAdministrationService users,
        CancellationToken cancellationToken)
    {
        var result = await users.GetUserAsync(id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<PagedResponse<AuditLogEntryResponse>>, ValidationProblem>> ListAuditLogAsync(
        UserAdministrationService users,
        CancellationToken cancellationToken,
        Guid? userId = null,
        string? action = null,
        string? category = null,
        string? result = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        string? search = null,
        int page = 1,
        int pageSize = 20)
    {
        var errors = new Dictionary<string, string[]>();
        if (category is not null && !AuditCategories.All.Contains(category.Trim().ToLowerInvariant()))
        {
            errors["category"] = [$"Use one of: {string.Join(", ", AuditCategories.All)}."];
        }

        if (result is not null && result.Trim().ToLowerInvariant() is not ("success" or "failed"))
        {
            errors["result"] = ["Use one of: success, failed."];
        }

        if (from is not null && to is not null && from > to)
        {
            errors["from"] = ["\"from\" must be on or before \"to\"."];
        }

        if (errors.Count > 0)
        {
            return EndpointHelpers.ToValidationProblem(errors);
        }

        var filter = new AuditLogQuery(userId, action, category, result, from, to, search, page, pageSize);
        return TypedResults.Ok(await users.ListAuditLogAsync(filter, cancellationToken));
    }

    private static async Task<Results<Ok<AuditLogEntryResponse>, ProblemHttpResult>> GetAuditEntryAsync(
        Guid id,
        UserAdministrationService users,
        CancellationToken cancellationToken)
    {
        var entry = await users.GetAuditEntryAsync(id, cancellationToken);
        return entry.IsSuccess ? TypedResults.Ok(entry.Value) : entry.Error.ToProblem();
    }
}
