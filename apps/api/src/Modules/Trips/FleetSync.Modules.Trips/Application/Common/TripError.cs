using System.Diagnostics.CodeAnalysis;
using FleetSync.Modules.Trips.Domain;
using Microsoft.AspNetCore.Http;

namespace FleetSync.Modules.Trips.Application.Common;

/// <summary>
/// An expected failure (order not ready, driver already booked…), returned instead of thrown. The endpoint turns it
/// into an RFC 9457 problem whose <see cref="Code"/> is sent as "errorCode".
/// </summary>
internal sealed record TripError(
    string Code,
    int StatusCode,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, object?>? Extensions = null);

/// <summary>Success with a <typeparamref name="T"/>, or a <see cref="TripError"/>.</summary>
internal readonly struct Result<T>
{
    private Result(T? value, TripError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public TripError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(TripError error) => new(default, error);
}

/// <summary>Every error the coordinator trip endpoints return (trips-availability-plan.md §7).</summary>
internal static class TripErrors
{
    public static TripError OrderNotReady(string orderNumber) => new(
        "trips.order_not_ready",
        StatusCodes.Status409Conflict,
        "Order not ready for a trip",
        $"{orderNumber} isn't ready for a trip: it must be accepted and paid, and not already have a trip.");

    public static TripError VehicleNotFound(Guid vehicleId) => new(
        "fleet.vehicle_not_found",
        StatusCodes.Status404NotFound,
        "Vehicle not found",
        $"No vehicle with id {vehicleId} exists.");

    public static TripError VehicleUnavailable(string plate, IReadOnlyList<string> reasons, IReadOnlyList<string> conflicts) => new(
        "trips.vehicle_unavailable",
        StatusCodes.Status409Conflict,
        "Vehicle not available",
        conflicts.Count > 0
            ? $"{plate} is already booked for {string.Join(", ", conflicts)} at that time."
            : $"{plate} can't be used now ({string.Join(", ", reasons)}).",
        Details(reasons, conflicts));

    public static TripError VehicleTooSmall(string plate, IReadOnlyList<string> reasons) => new(
        "trips.vehicle_too_small",
        StatusCodes.Status409Conflict,
        "Vehicle too small",
        $"{plate} can't carry this order ({string.Join(", ", reasons)}).",
        Details(reasons, []));

    public static TripError DriverUnavailable(string name, IReadOnlyList<string> reasons, IReadOnlyList<string> conflicts) => new(
        "trips.driver_unavailable",
        StatusCodes.Status409Conflict,
        "Driver not available",
        conflicts.Count > 0
            ? $"{name} is already driving {string.Join(", ", conflicts)} at that time."
            : $"{name} can't be assigned ({string.Join(", ", reasons)}).",
        Details(reasons, conflicts));

    public static TripError LicenceNotValid(string name, IReadOnlyList<string> reasons) => new(
        "trips.licence_not_valid",
        StatusCodes.Status409Conflict,
        "Driving licence not valid for this trip",
        $"{name}'s licence doesn't cover this trip ({string.Join(", ", reasons)}).",
        Details(reasons, []));

    public static TripError MechanicUnavailable(string name, IReadOnlyList<string> reasons, IReadOnlyList<string> conflicts) => new(
        "trips.mechanic_unavailable",
        StatusCodes.Status409Conflict,
        "Mechanic not available",
        conflicts.Count > 0
            ? $"{name} already supports {string.Join(", ", conflicts)} at that time."
            : $"{name} can't be assigned ({string.Join(", ", reasons)}).",
        Details(reasons, conflicts));

    public static TripError ConcurrentChange(string orderNumber) => new(
        TripErrorCodes.ConcurrentChange,
        StatusCodes.Status409Conflict,
        "The order changed",
        $"{orderNumber} was changed by someone else just now. Reload and try again.");

    private static Dictionary<string, object?> Details(IReadOnlyList<string> reasons, IReadOnlyList<string> conflicts) =>
        new() { ["reasons"] = reasons, ["conflictingTrips"] = conflicts };
}
