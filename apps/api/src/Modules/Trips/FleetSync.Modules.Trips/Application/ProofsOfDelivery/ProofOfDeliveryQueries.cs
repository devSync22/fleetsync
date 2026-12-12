using System.Text.Json;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.ProofsOfDelivery;

/// <summary>
/// Reads a trip's proof of delivery: for the trip's driver and for coordinators (plan §4), and for other modules through
/// <see cref="ITripProofOfDelivery"/>. Pass <c>driverUserId</c> for a driver: another driver's trip is then "not found".
/// </summary>
internal sealed class ProofOfDeliveryQueries(TripsDbContext db, IStaffDirectory staff, ITripEvidenceStore store)
    : ITripProofOfDelivery
{
    public async Task<Result<ProofOfDeliveryResponse>> GetAsync(
        string tripNumber, Guid? driverUserId, CancellationToken cancellationToken)
    {
        var trip = await FindTripAsync(tripNumber, driverUserId, cancellationToken);
        if (trip is null)
        {
            return DriverTripErrors.NotFound(tripNumber);
        }

        var pod = await db.ProofsOfDelivery.AsNoTracking().Include(p => p.Photos)
            .FirstOrDefaultAsync(p => p.TripId == trip.Id, cancellationToken);
        if (pod is null)
        {
            return ProofOfDeliveryErrors.NotFound(tripNumber);
        }

        var submitter = (await staff.FindUsersAsync([pod.SubmittedByUserId], cancellationToken)).FirstOrDefault();
        return new ProofOfDeliveryResponse(
            pod.Id,
            trip.Id,
            trip.TripNumber,
            pod.RecipientName,
            pod.CargoCondition,
            pod.Notes,
            pod.Signature is { } s ? new SignatureResponse(s.Paths, s.PadWidth, s.PadHeight, s.SignedAt) : null,
            pod.Photos.OrderBy(f => f.Position).Select(f => new EvidencePhotoResponse(f.Id, f.FileName, f.ContentType, f.SizeBytes)).ToList(),
            pod.SubmittedAt,
            new SubmittedByResponse(pod.SubmittedByUserId, submitter?.FullName),
            trip.Stage);
    }

    /// <summary>One delivery photo's bytes, only through the trip it belongs to.</summary>
    public async Task<Result<EvidenceDownload>> OpenPhotoAsync(
        string tripNumber, Guid? driverUserId, Guid photoId, CancellationToken cancellationToken)
    {
        if (!store.IsAvailable)
        {
            return ProofOfDeliveryErrors.StorageUnavailable;
        }

        var trip = await FindTripAsync(tripNumber, driverUserId, cancellationToken);
        if (trip is null)
        {
            return DriverTripErrors.NotFound(tripNumber);
        }

        var photo = await db.ProofsOfDelivery.AsNoTracking()
            .Where(p => p.TripId == trip.Id)
            .SelectMany(p => p.Photos)
            .FirstOrDefaultAsync(f => f.Id == photoId, cancellationToken);
        var content = photo is null ? null : await store.OpenReadAsync(photo.StorageKey, cancellationToken);
        return content is null
            ? ProofOfDeliveryErrors.PhotoNotFound(tripNumber)
            : new EvidenceDownload(content, photo!.ContentType, photo.FileName);
    }

    public async Task<ProofOfDeliverySummary?> FindAsync(Guid tripId, CancellationToken cancellationToken = default)
    {
        var row = await db.ProofsOfDelivery.AsNoTracking()
            .Where(p => p.TripId == tripId)
            .Join(db.Trips, p => p.TripId, t => t.Id, (p, t) => new { Pod = p, t.TripNumber, PhotoCount = p.Photos.Count })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new ProofOfDeliverySummary(
                tripId,
                row.TripNumber,
                row.Pod.RecipientName,
                JsonNamingPolicy.KebabCaseLower.ConvertName(row.Pod.CargoCondition.ToString()),
                row.Pod.Notes,
                row.PhotoCount,
                row.Pod.Signature is not null,
                row.Pod.SubmittedAt,
                row.Pod.SubmittedByUserId);
    }

    private Task<Trip?> FindTripAsync(string tripNumber, Guid? driverUserId, CancellationToken cancellationToken) =>
        db.Trips.AsNoTracking()
            .Where(t => t.TripNumber == tripNumber && (driverUserId == null || t.DriverUserId == driverUserId))
            .FirstOrDefaultAsync(cancellationToken);
}
