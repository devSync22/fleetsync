using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Fleet.Application;

/// <summary>One vehicle as the Fleet Administrator's Vehicles screens show it (KAN-233).</summary>
internal sealed record AdminVehicleResponse(
    Guid Id,
    string Plate,
    string? Make,
    string Model,
    int? ModelYear,
    string? ChassisNumber,
    VehicleType VehicleType,
    decimal CapacityTonnes,
    string HomeBase,
    VehicleStatus Status,
    int CurrentOdometerKm,
    DateTimeOffset CreatedAt);

/// <summary>
/// Vehicles per stored status, for the filter cards. Trip-based states (on trip, trip scheduled) are not stored in
/// the Fleet module and are not counted here (the coordinator's Availability page shows them).
/// </summary>
internal sealed record VehicleStatusCounts(int All, int Available, int UnderMaintenance, int OutOfService, int Retired);

/// <summary>A page of vehicles plus the counts per status (over the whole fleet, not just this page).</summary>
internal sealed record AdminVehicleListResponse(
    IReadOnlyList<AdminVehicleResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    VehicleStatusCounts StatusCounts);

/// <summary>
/// Filters of GET /api/fleet/admin/vehicles. Retired vehicles are left out unless <c>Status</c> asks for them.
/// <c>Search</c> matches the plate, make, model or chassis number.
/// </summary>
internal sealed record AdminVehicleQuery(string? Search, VehicleType? Type, VehicleStatus? Status, int Page, int PageSize);

/// <summary>
/// Body of POST /api/fleet/admin/vehicles and PUT /api/fleet/admin/vehicles/{plate}. <see cref="Plate"/> is used only
/// when adding (an existing vehicle keeps its plate); <see cref="OdometerKm"/> on an edit may only go up and is saved
/// as a manual odometer reading.
/// </summary>
internal sealed record SaveVehicleRequest(
    string? Plate,
    string? Make,
    string Model,
    int? ModelYear,
    string? ChassisNumber,
    VehicleType VehicleType,
    decimal CapacityTonnes,
    string HomeBase,
    int OdometerKm);

/// <summary>Body of PUT /api/fleet/admin/vehicles/{plate}/status.</summary>
internal sealed record SetVehicleStatusRequest(VehicleStatus Status);

/// <summary>An expected failure, turned into a problem response with a stable "errorCode" by the endpoints.</summary>
internal sealed record FleetError(string Code, int StatusCode, string Title, string Detail);

/// <summary>Either a value or a <see cref="FleetError"/>.</summary>
internal readonly record struct FleetResult<T>(T? Value, FleetError? Error)
{
    public bool IsSuccess => Error is null;

    public static implicit operator FleetResult<T>(T value) => new(value, null);

    public static implicit operator FleetResult<T>(FleetError error) => new(default, error);
}

/// <summary>
/// Manage Vehicles for the Fleet Administrator (use case "Manage Vehicles", KAN-233): list with filters and status
/// counts, add, edit, and change the stored status (available, under maintenance, out of service, retired).
/// Vehicles are never deleted; a retired vehicle stays retired.
/// </summary>
internal sealed class VehicleAdministration(FleetDbContext db, TimeProvider clock)
{
    private const int MaxPageSize = 100;

    /// <summary>The earliest model year the form accepts.</summary>
    public const int MinModelYear = 1980;

    public async Task<AdminVehicleListResponse> ListAsync(AdminVehicleQuery filter, CancellationToken cancellationToken)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);

        var vehicles = db.Vehicles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim().ToLower();
            vehicles = vehicles.Where(v =>
                v.Plate.ToLower().Contains(text)
                || v.Model.ToLower().Contains(text)
                || (v.Make != null && v.Make.ToLower().Contains(text))
                || (v.ChassisNumber != null && v.ChassisNumber.ToLower().Contains(text)));
        }

        if (filter.Type is { } type)
        {
            vehicles = vehicles.Where(v => v.VehicleType == type);
        }

        // Retired vehicles only when asked for; every other list hides them.
        vehicles = filter.Status is { } status
            ? vehicles.Where(v => v.Status == status)
            : vehicles.Where(v => v.Status != VehicleStatus.Retired);

        var total = await vehicles.CountAsync(cancellationToken);
        var items = await vehicles
            .OrderBy(v => v.Plate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToResponse)
            .ToListAsync(cancellationToken);

        // Counts for the filter cards, over the whole fleet ("All" leaves retired vehicles out, like the list).
        var counts = await db.Vehicles.AsNoTracking()
            .GroupBy(v => v.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);
        int Count(VehicleStatus s) => counts.GetValueOrDefault(s);
        var statusCounts = new VehicleStatusCounts(
            Count(VehicleStatus.Available) + Count(VehicleStatus.UnderMaintenance) + Count(VehicleStatus.OutOfService),
            Count(VehicleStatus.Available),
            Count(VehicleStatus.UnderMaintenance),
            Count(VehicleStatus.OutOfService),
            Count(VehicleStatus.Retired));

        return new AdminVehicleListResponse(items, page, pageSize, total, statusCounts);
    }

    public async Task<FleetResult<AdminVehicleResponse>> GetAsync(string plate, CancellationToken cancellationToken)
    {
        var normalized = NormalizeOrNull(plate);
        var vehicle = normalized is null
            ? null
            : await db.Vehicles.AsNoTracking().Where(v => v.Plate == normalized).Select(ToResponse).SingleOrDefaultAsync(cancellationToken);
        return vehicle is null ? NotFound(plate) : vehicle;
    }

    /// <summary>Adds a vehicle (status Available) with its first odometer reading.</summary>
    public async Task<FleetResult<AdminVehicleResponse>> AddAsync(
        SaveVehicleRequest request,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var plate = Vehicle.NormalizePlate(request.Plate!);
        if (await db.Vehicles.AnyAsync(v => v.Plate == plate, cancellationToken))
        {
            return Conflict(FleetErrorCodes.PlateTaken, "Plate already registered", $"Another vehicle already has the plate {plate}.");
        }

        var chassisError = await CheckChassisAsync(request.ChassisNumber, exceptId: null, cancellationToken);
        if (chassisError is not null)
        {
            return chassisError;
        }

        var vehicle = Vehicle.Register(
            plate,
            request.Make,
            request.Model,
            request.VehicleType,
            request.CapacityTonnes,
            request.HomeBase,
            request.OdometerKm,
            adminId,
            clock.GetUtcNow(),
            request.ModelYear,
            request.ChassisNumber);
        db.Vehicles.Add(vehicle);

        var saved = await SaveAsync(cancellationToken);
        return saved is not null ? saved : ToResponseFn(vehicle);
    }

    /// <summary>Edits a vehicle's details; a higher odometer value is saved as a manual reading.</summary>
    public async Task<FleetResult<AdminVehicleResponse>> UpdateAsync(
        string plate,
        SaveVehicleRequest request,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var vehicle = await FindTrackedAsync(plate, cancellationToken);
        if (vehicle is null)
        {
            return NotFound(plate);
        }

        if (vehicle.Status == VehicleStatus.Retired)
        {
            return Conflict(FleetErrorCodes.VehicleRetired, "Vehicle retired", $"{vehicle.Plate} is retired and can't be changed.");
        }

        if (!vehicle.CanRecord(request.OdometerKm))
        {
            return Conflict(
                FleetErrorCodes.OdometerBelowLast,
                "Odometer can't go down",
                $"{vehicle.Plate} is at {vehicle.CurrentOdometerKm:N0} km; enter that value or higher.");
        }

        var chassisError = await CheckChassisAsync(request.ChassisNumber, vehicle.Id, cancellationToken);
        if (chassisError is not null)
        {
            return chassisError;
        }

        vehicle.UpdateDetails(
            request.Make, request.Model, request.ModelYear, request.ChassisNumber, request.VehicleType,
            request.CapacityTonnes, request.HomeBase);

        // Only a real change becomes a reading, so saving the form again doesn't fill the history.
        if (request.OdometerKm > vehicle.CurrentOdometerKm)
        {
            vehicle.RecordReading(request.OdometerKm, OdometerSource.Manual, adminId, clock.GetUtcNow());
        }

        var saved = await SaveAsync(cancellationToken);
        return saved is not null ? saved : ToResponseFn(vehicle);
    }

    /// <summary>
    /// Sets the stored status. Retiring is final. Trips already assigned to the vehicle are not changed here: the
    /// coordinator sees the new status on the Availability page and reassigns (DI-48).
    /// </summary>
    public async Task<FleetResult<AdminVehicleResponse>> SetStatusAsync(
        string plate,
        VehicleStatus status,
        CancellationToken cancellationToken)
    {
        var vehicle = await FindTrackedAsync(plate, cancellationToken);
        if (vehicle is null)
        {
            return NotFound(plate);
        }

        if (vehicle.Status == VehicleStatus.Retired && status != VehicleStatus.Retired)
        {
            return Conflict(FleetErrorCodes.VehicleRetired, "Vehicle retired", $"{vehicle.Plate} is retired and can't be brought back.");
        }

        vehicle.ChangeStatus(status);
        var saved = await SaveAsync(cancellationToken);
        return saved is not null ? saved : ToResponseFn(vehicle);
    }

    /// <summary>
    /// Field checks for the Add / Edit form, as camelCase field → messages (empty when valid).
    /// <paramref name="isNew"/>: the plate is required only when adding.
    /// </summary>
    public Dictionary<string, string[]> Validate(SaveVehicleRequest request, bool isNew)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = [message];

        if (isNew && string.IsNullOrWhiteSpace(request.Plate))
        {
            Add("plate", "Enter the registration number, e.g. WP CAB-4521.");
        }
        else if (isNew && request.Plate!.Trim().Length > 20)
        {
            Add("plate", "Use at most 20 characters.");
        }

        if (string.IsNullOrWhiteSpace(request.Model))
        {
            Add("model", "Enter the model, e.g. Isuzu NPR.");
        }
        else if (request.Model.Trim().Length > 80)
        {
            Add("model", "Use at most 80 characters.");
        }

        if (request.Make?.Trim().Length > 60)
        {
            Add("make", "Use at most 60 characters.");
        }

        var nextYear = clock.GetUtcNow().Year + 1;
        if (request.ModelYear is { } year && (year < MinModelYear || year > nextYear))
        {
            Add("modelYear", $"Enter a year between {MinModelYear} and {nextYear}.");
        }

        if (request.ChassisNumber?.Trim().Length > 40)
        {
            Add("chassisNumber", "Use at most 40 characters.");
        }

        if (!Enum.IsDefined(request.VehicleType))
        {
            Add("vehicleType", "Choose a vehicle type: light-5, heavy-9, heavy-14.");
        }

        if (request.CapacityTonnes <= 0 || request.CapacityTonnes > 100)
        {
            Add("capacityTonnes", "Enter the load capacity in tonnes (more than 0, at most 100).");
        }

        if (string.IsNullOrWhiteSpace(request.HomeBase))
        {
            Add("homeBase", "Enter where the vehicle is kept, e.g. Colombo depot.");
        }
        else if (request.HomeBase.Trim().Length > 120)
        {
            Add("homeBase", "Use at most 120 characters.");
        }

        if (request.OdometerKm < 0)
        {
            Add("odometerKm", "The odometer can't be negative.");
        }

        return errors;
    }

    private async Task<FleetError?> CheckChassisAsync(string? chassisNumber, Guid? exceptId, CancellationToken cancellationToken)
    {
        var chassis = Vehicle.NormalizeChassis(chassisNumber);
        if (chassis is null)
        {
            return null;
        }

        var taken = await db.Vehicles.AnyAsync(v => v.ChassisNumber == chassis && v.Id != exceptId, cancellationToken);
        return taken
            ? new FleetError(FleetErrorCodes.ChassisTaken, StatusCodes.Status409Conflict, "Chassis number already registered",
                $"Another vehicle already has the chassis number {chassis}.")
            : null;
    }

    private async Task<Vehicle?> FindTrackedAsync(string plate, CancellationToken cancellationToken)
    {
        var normalized = NormalizeOrNull(plate);
        return normalized is null ? null : await db.Vehicles.SingleOrDefaultAsync(v => v.Plate == normalized, cancellationToken);
    }

    /// <summary>Saves, turning a lost race (two admins, or a trip reading at the same moment) into a 409.</summary>
    private async Task<FleetError?> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new FleetError(FleetErrorCodes.ConcurrentChange, StatusCodes.Status409Conflict, "Vehicle changed meanwhile",
                "Someone else changed this vehicle at the same time. Reload it and try again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // The checks above passed, but another request added the same plate or chassis number first.
            return new FleetError(FleetErrorCodes.PlateTaken, StatusCodes.Status409Conflict, "Vehicle already registered",
                "Another vehicle with the same plate or chassis number was just added.");
        }
    }

    private static string? NormalizeOrNull(string plate) => string.IsNullOrWhiteSpace(plate) ? null : Vehicle.NormalizePlate(plate);

    private static FleetError NotFound(string plate) =>
        new(FleetErrorCodes.VehicleNotFound, StatusCodes.Status404NotFound, "Vehicle not found", $"No vehicle has the plate {plate}.");

    private static FleetError Conflict(string code, string title, string detail) =>
        new(code, StatusCodes.Status409Conflict, title, detail);

    private static readonly System.Linq.Expressions.Expression<Func<Vehicle, AdminVehicleResponse>> ToResponse = v => new AdminVehicleResponse(
        v.Id, v.Plate, v.Make, v.Model, v.ModelYear, v.ChassisNumber, v.VehicleType, v.CapacityTonnes, v.HomeBase, v.Status,
        v.CurrentOdometerKm, v.CreatedAt);

    // Compiled once (declared after ToResponse: static fields initialise in order) for vehicles already in memory.
    private static readonly Func<Vehicle, AdminVehicleResponse> ToResponseFn = ToResponse.Compile();
}
