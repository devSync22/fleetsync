using System.Text.Json.Serialization;

namespace FleetSync.Modules.Auth.Contracts;

/// <summary>
/// Read-only view of staff accounts for other modules. Trips uses it to list the drivers and mechanics a coordinator
/// can assign, to check a driver's licence against the vehicle, and to show names and phones on trip screens.
/// Other modules never read the identity tables directly.
/// </summary>
public interface IStaffDirectory
{
    /// <summary>Drivers whose account is active (not deactivated by a Fleet Administrator), ordered by name.</summary>
    Task<IReadOnlyList<StaffDriver>> ListActiveDriversAsync(CancellationToken cancellationToken = default);

    /// <summary>Mechanics whose account is active, ordered by name.</summary>
    Task<IReadOnlyList<StaffMechanic>> ListActiveMechanicsAsync(CancellationToken cancellationToken = default);

    /// <summary>One driver, active or not (check <see cref="StaffDriver.IsActive"/>); null if the user is not a driver.</summary>
    Task<StaffDriver?> FindDriverAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>One mechanic, active or not; null if the user is not a mechanic.</summary>
    Task<StaffMechanic?> FindMechanicAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Any accounts by id (staff or customer), for showing names on lists and sending emails. Ids that don't exist are
    /// left out, so the result can be shorter than the input.
    /// </summary>
    Task<IReadOnlyList<UserSummary>> FindUsersAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sri Lankan driving licence groups, smallest to largest. Serialized as "light", "light-lorry", "heavy",
/// "heavy-trailer", the same strings the mobile app and the driver application form use.
/// </summary>
public enum DriverLicenceClass
{
    [JsonStringEnumMemberName("light")]
    Light = 1,

    [JsonStringEnumMemberName("light-lorry")]
    LightLorry = 2,

    [JsonStringEnumMemberName("heavy")]
    Heavy = 3,

    [JsonStringEnumMemberName("heavy-trailer")]
    HeavyTrailer = 4,
}

/// <summary>A driver account with the licence details assignment needs.</summary>
/// <param name="UserId">The account id (JWT "sub"), stored on trips as the driver.</param>
/// <param name="FullName">As shown in the apps.</param>
/// <param name="Phone">Mobile number, if the account has one.</param>
/// <param name="Email">Sign-in email.</param>
/// <param name="IsActive">False when a Fleet Administrator has deactivated the account.</param>
/// <param name="LicenceClass">The licence group held.</param>
/// <param name="LicenceExpiry">Null when it was never collected (the forms make it optional today).</param>
public sealed record StaffDriver(
    Guid UserId,
    string FullName,
    string? Phone,
    string? Email,
    bool IsActive,
    DriverLicenceClass LicenceClass,
    DateOnly? LicenceExpiry)
{
    /// <summary>
    /// True when the licence is known to be valid on <paramref name="date"/> (expiry on or after it).
    /// A missing expiry counts as not valid: the coordinator can't confirm the licence, so the driver
    /// isn't offered until the expiry is recorded.
    /// </summary>
    public bool LicenceValidOn(DateOnly date) => LicenceExpiry is { } expiry && expiry >= date;
}

/// <summary>A mechanic account.</summary>
public sealed record StaffMechanic(Guid UserId, string FullName, string? Phone, string? Email, bool IsActive);

/// <summary>Any account: name, contact details and its role ("driver", "mechanic", "coordinator", "customer"…).</summary>
public sealed record UserSummary(Guid UserId, string FullName, string? Phone, string? Email, string? Role, bool IsActive);
