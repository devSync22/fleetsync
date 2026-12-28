using System.Security.Claims;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

/// <summary>Driver — Home, Trips and Profile reads under /api/trips/driver (trips-driver-module-plan.md §4).</summary>
internal static class DriverTripEndpoints
{
    /// <summary>3 loading photos × 5 MB plus the fields (same limit as the proof of delivery).</summary>
    private const long MaxPhotoRequestBytes = 16 * 1024 * 1024;

    public static void MapDriverTripEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/today", GetTodayAsync)
            .WithName("GetDriverTodayTrip")
            .WithSummary("The trip in progress, otherwise the one scheduled today (assigned first, then completed); " +
                         "204 when there is none");

        group.MapGet("/upcoming", GetUpcomingAsync)
            .WithName("GetDriverUpcomingTrips")
            .WithSummary("Assigned trips on later days, soonest first (page, pageSize: default 20, max 100)")
            .WithValidation<DriverTripPageQuery>();

        group.MapGet("/history", GetHistoryAsync)
            .WithName("GetDriverTripHistory")
            .WithSummary("Completed and cancelled trips, newest first (page, pageSize: default 20, max 100)")
            .WithValidation<DriverTripPageQuery>();

        group.MapGet("/stats/week", GetWeeklyStatsAsync)
            .WithName("GetDriverWeeklyStats")
            .WithSummary("Trips completed since Monday 00:00 Sri Lanka time and the distance driven");

        group.MapGet("/profile", GetProfileAsync)
            .WithName("GetDriverProfile")
            .WithSummary("The signed-in driver's profile; fields not yet available are null");

        group.MapGet("/{tripNumber}", GetTripAsync)
            .WithName("GetDriverTrip")
            .WithSummary("One of the driver's trips by number; 404 for any trip not assigned to them");
    }

    /// <summary>
    /// The driver's steps under /api/trips/{tripNumber} (plan §4, KAN-310). Each returns the updated trip; repeating a
    /// step that is already done returns the trip as it is.
    /// </summary>
    public static void MapDriverTripStepEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/{tripNumber}/start", StartAsync)
            .WithName("StartDriverTrip")
            .WithSummary("Start an assigned trip scheduled today with the starting odometer (≥ the vehicle's last reading)")
            .WithValidation<StartTripRequest>();

        group.MapPost("/{tripNumber}/pickup", PickupAsync)
            .WithName("ConfirmDriverTripPickup")
            .WithSummary("Confirm the cargo pickup (multipart: handedOverBy, cargoCondition, sealNumber?, photos 0–3 " +
                         "JPEG/PNG/WebP ≤ 5 MB). Locks cancellation (DI-06)")
            .WithValidation<PickupTripForm>()
            .WithMetadata(new RequestSizeLimitAttribute(MaxPhotoRequestBytes))
            // A bearer-token API: no cookie auth, so no cross-site form posts to guard against (same as Auth's uploads).
            .DisableAntiforgery();

        group.MapPost("/{tripNumber}/notes", AddNoteAsync)
            .WithName("AddDriverTripNote")
            .WithSummary("Add a note (1–500 characters) to a trip in progress; the coordinator sees it with the trip")
            .WithValidation<AddTripNoteRequest>();

        group.MapPost("/{tripNumber}/complete", CompleteAsync)
            .WithName("CompleteDriverTrip")
            .WithSummary("Complete the trip with the ending odometer (> the starting reading)")
            .WithValidation<CompleteTripRequest>();
    }

    private static async Task<Results<Ok<DriverTripResponse>, ProblemHttpResult>> StartAsync(
        string tripNumber, StartTripRequest request, ClaimsPrincipal user, DriverTripSteps steps,
        CancellationToken cancellationToken) =>
        ToResult(await steps.StartAsync(user.GetUserId(), tripNumber, request.StartOdometerKm!.Value, cancellationToken));

    private static async Task<Results<Ok<DriverTripResponse>, ProblemHttpResult>> PickupAsync(
        string tripNumber, [FromForm] PickupTripForm form, IFormFileCollection files, ClaimsPrincipal user,
        DriverTripSteps steps, CancellationToken cancellationToken)
    {
        var photos = files.Select(f => new UploadedPhoto(f.FileName, f.Length, f.OpenReadStream)).ToList();
        return ToResult(await steps.PickupAsync(user.GetUserId(), tripNumber, form, photos, cancellationToken));
    }

    private static async Task<Results<Created<TripNoteResponse>, ProblemHttpResult>> AddNoteAsync(
        string tripNumber, AddTripNoteRequest request, ClaimsPrincipal user, DriverTripSteps steps,
        CancellationToken cancellationToken)
    {
        var result = await steps.AddNoteAsync(user.GetUserId(), tripNumber, request.Text!, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"/api/trips/driver/{Uri.EscapeDataString(tripNumber)}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DriverTripResponse>, ProblemHttpResult>> CompleteAsync(
        string tripNumber, CompleteTripRequest request, ClaimsPrincipal user, DriverTripSteps steps,
        CancellationToken cancellationToken) =>
        ToResult(await steps.CompleteAsync(user.GetUserId(), tripNumber, request.EndOdometerKm!.Value, cancellationToken));

    private static Results<Ok<DriverTripResponse>, ProblemHttpResult> ToResult(
        FleetSync.Modules.Trips.Application.Common.Result<DriverTripResponse> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();

    private static async Task<Results<Ok<DriverTripResponse>, NoContent>> GetTodayAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken) =>
        await trips.GetTodayAsync(user.GetUserId(), cancellationToken) is { } trip
            ? TypedResults.Ok(trip)
            : TypedResults.NoContent();

    private static async Task<Ok<PagedResponse<DriverTripResponse>>> GetUpcomingAsync(
        [AsParameters] DriverTripPageQuery page, ClaimsPrincipal user, DriverTripQueries trips,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetUpcomingAsync(user.GetUserId(), page, cancellationToken));

    private static async Task<Ok<PagedResponse<DriverTripResponse>>> GetHistoryAsync(
        [AsParameters] DriverTripPageQuery page, ClaimsPrincipal user, DriverTripQueries trips,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetHistoryAsync(user.GetUserId(), page, cancellationToken));

    private static async Task<Ok<WeeklyStatsResponse>> GetWeeklyStatsAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken) =>
        TypedResults.Ok(await trips.GetWeeklyStatsAsync(user.GetUserId(), cancellationToken));

    private static async Task<Results<Ok<DriverProfileResponse>, ProblemHttpResult>> GetProfileAsync(
        ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetProfileAsync(user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<DriverTripResponse>, ProblemHttpResult>> GetTripAsync(
        string tripNumber, ClaimsPrincipal user, DriverTripQueries trips, CancellationToken cancellationToken)
    {
        var result = await trips.GetTripAsync(user.GetUserId(), tripNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
