using System.Security.Claims;
using FleetSync.Application.Security;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Trips.Endpoints;

internal static class TripsPolicies
{
    /// <summary>
    /// Who reads a proof of delivery (plan §4): the trip's driver and coordinators. shortcut: module-local until the team
    /// agrees a shared policy with this role list; the customer joins with the customer side (plan §4).
    /// </summary>
    public const string ProofOfDeliveryReader = "RequireTripProofOfDeliveryReader";

    public static readonly string[] ProofOfDeliveryReaderRoles = [FleetSyncRoles.Coordinator, FleetSyncRoles.Driver];
}

/// <summary>Proof of delivery under /api/trips/{tripNumber}/proof-of-delivery (plan §4, KAN-317/318).</summary>
internal static class ProofOfDeliveryEndpoints
{
    /// <summary>3 photos × 5 MB plus the fields; anything bigger is refused by the server before it is read.</summary>
    private const long MaxRequestBytes = 16 * 1024 * 1024;

    /// <summary>Submitting: drivers only (mapped in the driver steps group).</summary>
    public static void MapProofOfDeliverySubmit(this RouteGroupBuilder group) =>
        group.MapPost("/{tripNumber}/proof-of-delivery", SubmitAsync)
            .WithName("SubmitProofOfDelivery")
            .WithSummary("Proof of delivery (multipart: recipientName, cargoCondition, notes?, signature? as JSON, " +
                         "photos 0–3 JPEG/PNG/WebP ≤ 5 MB). Stage picked-up only; once per trip")
            .WithValidation<ProofOfDeliveryForm>()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            // A bearer-token API: no cookie auth, so no cross-site form posts to guard against (same as Auth's uploads).
            .DisableAntiforgery();

    /// <summary>Reading: the trip's driver and coordinators.</summary>
    public static void MapProofOfDeliveryReads(this RouteGroupBuilder group)
    {
        group.MapGet("/{tripNumber}/proof-of-delivery", GetAsync)
            .WithName("GetProofOfDelivery")
            .WithSummary("The trip's proof of delivery; a driver sees only their own trips");

        group.MapGet("/{tripNumber}/proof-of-delivery/photos/{photoId:guid}", GetPhotoAsync)
            .WithName("GetProofOfDeliveryPhoto")
            .WithSummary("One delivery photo, as a download (never a public URL)")
            .Produces(StatusCodes.Status200OK, typeof(Stream), "image/jpeg", "image/png", "image/webp")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Created<ProofOfDeliveryResponse>, ProblemHttpResult>> SubmitAsync(
        string tripNumber, [FromForm] ProofOfDeliveryForm form, IFormFileCollection files, ClaimsPrincipal user,
        DriverTripSteps steps, CancellationToken cancellationToken)
    {
        var photos = files.Select(f => new UploadedPhoto(f.FileName, f.Length, f.OpenReadStream)).ToList();
        var result = await steps.SubmitProofOfDeliveryAsync(user.GetUserId(), tripNumber, form, photos, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"/api/trips/{Uri.EscapeDataString(tripNumber)}/proof-of-delivery", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<ProofOfDeliveryResponse>, ProblemHttpResult>> GetAsync(
        string tripNumber, ClaimsPrincipal user, ProofOfDeliveryQueries proofs, CancellationToken cancellationToken)
    {
        var result = await proofs.GetAsync(tripNumber, DriverFilter(user), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<IResult> GetPhotoAsync(
        string tripNumber, Guid photoId, ClaimsPrincipal user, ProofOfDeliveryQueries proofs,
        CancellationToken cancellationToken)
    {
        var result = await proofs.OpenPhotoAsync(tripNumber, DriverFilter(user), photoId, cancellationToken);

        // A download with the type the server detected at upload, so a browser never renders it as something else.
        return result.IsSuccess
            ? TypedResults.File(result.Value.Content, result.Value.ContentType, result.Value.FileName)
            : result.Error.ToProblem();
    }

    /// <summary>A coordinator reads any trip; anyone else (a driver) only their own.</summary>
    private static Guid? DriverFilter(ClaimsPrincipal user) =>
        user.IsInRole(FleetSyncRoles.Coordinator) ? null : user.GetUserId();
}
