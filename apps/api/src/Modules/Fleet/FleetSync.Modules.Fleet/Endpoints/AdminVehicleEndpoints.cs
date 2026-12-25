using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using FleetSync.Modules.Fleet.Application;
using FleetSync.Modules.Fleet.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Fleet.Endpoints;

/// <summary>
/// The Fleet Administrator's Manage Vehicles endpoints (KAN-233), under /api/fleet/admin/vehicles. The group is
/// Fleet Administrator only; the coordinator keeps the read-only GET /api/fleet/vehicles.
/// A vehicle is addressed by its plate ("WP CAB-4521", URL-encoded).
/// </summary>
internal static class AdminVehicleEndpoints
{
    public static void MapAdminVehicleEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/vehicles", ListAsync)
            .WithName("AdminListVehicles")
            .WithSummary("Vehicles by plate with status counts (filter by search, type and status; retired only when asked)");

        group.MapGet("/vehicles/{plate}", GetAsync)
            .WithName("AdminGetVehicle")
            .WithSummary("One vehicle by plate, retired ones too");

        group.MapPost("/vehicles", AddAsync)
            .WithName("AdminAddVehicle")
            .WithSummary("Add a vehicle (status Available) with its first odometer reading");

        group.MapPut("/vehicles/{plate}", UpdateAsync)
            .WithName("AdminUpdateVehicle")
            .WithSummary("Edit a vehicle's details; a higher odometer value is saved as a manual reading");

        group.MapPut("/vehicles/{plate}/status", SetStatusAsync)
            .WithName("AdminSetVehicleStatus")
            .WithSummary("Set available, under-maintenance, out-of-service or retired (retiring is final)");
    }

    /// <summary>
    /// <c>type</c> and <c>status</c> are read as text and parsed with the JSON names ("light-5", "under-maintenance"):
    /// minimal APIs bind enum query values case-sensitively by C# name, so "retired" would otherwise be a bare 400.
    /// </summary>
    private static async Task<Results<Ok<AdminVehicleListResponse>, ValidationProblem>> ListAsync(
        VehicleAdministration vehicles,
        CancellationToken cancellationToken,
        string? search = null,
        string? type = null,
        string? status = null,
        int page = 1,
        int pageSize = 20)
    {
        var errors = new Dictionary<string, string[]>();
        VehicleType? typeFilter = null;
        if (type is not null)
        {
            if (FleetEndpointHelpers.TryParseEnum<VehicleType>(type, out var parsed))
            {
                typeFilter = parsed;
            }
            else
            {
                errors["type"] = [$"Use one of: {FleetEndpointHelpers.EnumOptions<VehicleType>()}."];
            }
        }

        VehicleStatus? statusFilter = null;
        if (status is not null)
        {
            if (FleetEndpointHelpers.TryParseEnum<VehicleStatus>(status, out var parsed))
            {
                statusFilter = parsed;
            }
            else
            {
                errors["status"] = [$"Use one of: {FleetEndpointHelpers.EnumOptions<VehicleStatus>()}."];
            }
        }

        if (errors.Count > 0)
        {
            return FleetEndpointHelpers.ToValidationProblem(errors);
        }

        return TypedResults.Ok(await vehicles.ListAsync(new AdminVehicleQuery(search, typeFilter, statusFilter, page, pageSize), cancellationToken));
    }

    private static async Task<Results<Ok<AdminVehicleResponse>, ProblemHttpResult>> GetAsync(
        string plate,
        VehicleAdministration vehicles,
        CancellationToken cancellationToken)
    {
        var result = await vehicles.GetAsync(plate, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Error!.ToProblem();
    }

    private static async Task<Results<Created<AdminVehicleResponse>, ValidationProblem, ProblemHttpResult>> AddAsync(
        SaveVehicleRequest request,
        ClaimsPrincipal user,
        VehicleAdministration vehicles,
        CancellationToken cancellationToken)
    {
        var errors = vehicles.Validate(request, isNew: true);
        if (errors.Count > 0)
        {
            return FleetEndpointHelpers.ToValidationProblem(errors);
        }

        var result = await vehicles.AddAsync(request, user.GetUserId(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"/api/fleet/admin/vehicles/{Uri.EscapeDataString(result.Value!.Plate)}", result.Value)
            : result.Error!.ToProblem();
    }

    private static async Task<Results<Ok<AdminVehicleResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        string plate,
        SaveVehicleRequest request,
        ClaimsPrincipal user,
        VehicleAdministration vehicles,
        CancellationToken cancellationToken)
    {
        var errors = vehicles.Validate(request, isNew: false);
        if (errors.Count > 0)
        {
            return FleetEndpointHelpers.ToValidationProblem(errors);
        }

        var result = await vehicles.UpdateAsync(plate, request, user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Error!.ToProblem();
    }

    private static async Task<Results<Ok<AdminVehicleResponse>, ProblemHttpResult>> SetStatusAsync(
        string plate,
        SetVehicleStatusRequest request,
        VehicleAdministration vehicles,
        CancellationToken cancellationToken)
    {
        var result = await vehicles.SetStatusAsync(plate, request.Status, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Error!.ToProblem();
    }
}

/// <summary>Problem responses in the same shape as the other modules ("errorCode", camelCase field errors).</summary>
internal static class FleetEndpointHelpers
{
    public static ProblemHttpResult ToProblem(this FleetError error) =>
        TypedResults.Problem(
            detail: error.Detail,
            statusCode: error.StatusCode,
            title: error.Title,
            extensions: new Dictionary<string, object?> { ["errorCode"] = error.Code });

    public static ValidationProblem ToValidationProblem(Dictionary<string, string[]> errors) =>
        // Same code and title as Auth and Orders, so the web handles every module's 400 the same way.
        TypedResults.ValidationProblem(
            errors,
            title: "Some fields need attention",
            extensions: new Dictionary<string, object?> { ["errorCode"] = "validation_failed" });

    /// <summary>
    /// An enum value by its wire name, case-insensitive: the <see cref="JsonStringEnumMemberNameAttribute"/> when the
    /// member has one ("light-5"), otherwise the API's kebab-case name ("under-maintenance").
    /// </summary>
    public static bool TryParseEnum<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var member in Enum.GetValues<TEnum>())
        {
            if (string.Equals(WireName(member), value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                result = member;
                return true;
            }
        }

        return false;
    }

    /// <summary>"light-5, heavy-9, heavy-14": the accepted values, for error messages.</summary>
    public static string EnumOptions<TEnum>()
        where TEnum : struct, Enum =>
        string.Join(", ", Enum.GetValues<TEnum>().Select(m => WireName(m)));

    private static string WireName<TEnum>(TEnum member)
        where TEnum : struct, Enum
    {
        var name = member.ToString();
        var attribute = typeof(TEnum).GetField(name)?.GetCustomAttributes(typeof(JsonStringEnumMemberNameAttribute), false)
            .OfType<JsonStringEnumMemberNameAttribute>()
            .FirstOrDefault();
        return attribute?.Name ?? JsonNamingPolicy.KebabCaseLower.ConvertName(name);
    }

    /// <summary>The signed-in user's id: the access token's "sub" claim (the Auth module keeps short claim names).</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub") ?? throw new InvalidOperationException("The access token has no subject claim."));
}
