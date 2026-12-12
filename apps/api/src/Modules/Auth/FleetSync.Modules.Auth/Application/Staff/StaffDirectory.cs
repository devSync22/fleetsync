using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Domain.Applications;
using FleetSync.Modules.Auth.Domain.Roles;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Auth.Application.Staff;

/// <summary>
/// Read-only staff lookups for other modules (<see cref="IStaffDirectory"/>). Joins the EER subtype rows (DRIVER,
/// MECHANIC) with the Identity user for the name, phone, email and active flag. Nothing here changes data.
/// </summary>
internal sealed class StaffDirectory(AuthDbContext db) : IStaffDirectory
{
    public async Task<IReadOnlyList<StaffDriver>> ListActiveDriversAsync(CancellationToken cancellationToken = default)
    {
        var rows = await Drivers()
            .Where(x => x.User.IsActive)
            .OrderBy(x => x.User.FullName)
            .Select(x => new { x.User.Id, x.User.FullName, x.User.PhoneNumber, x.User.Email, x.User.IsActive, x.Driver.LicenceClass, x.Driver.LicenceExpiry })
            .ToListAsync(cancellationToken);

        return rows.ConvertAll(r => new StaffDriver(
            r.Id, r.FullName, r.PhoneNumber, r.Email, r.IsActive, ToContract(r.LicenceClass), r.LicenceExpiry));
    }

    public async Task<IReadOnlyList<StaffMechanic>> ListActiveMechanicsAsync(CancellationToken cancellationToken = default) =>
        await Mechanics()
            .Where(u => u.IsActive)
            .OrderBy(u => u.FullName)
            .Select(u => new StaffMechanic(u.Id, u.FullName, u.PhoneNumber, u.Email, u.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<StaffDriver?> FindDriverAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var row = await Drivers()
            .Where(x => x.User.Id == userId)
            .Select(x => new { x.User.Id, x.User.FullName, x.User.PhoneNumber, x.User.Email, x.User.IsActive, x.Driver.LicenceClass, x.Driver.LicenceExpiry })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new StaffDriver(row.Id, row.FullName, row.PhoneNumber, row.Email, row.IsActive, ToContract(row.LicenceClass), row.LicenceExpiry);
    }

    public Task<StaffMechanic?> FindMechanicAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Mechanics()
            .Where(u => u.Id == userId)
            .Select(u => new StaffMechanic(u.Id, u.FullName, u.PhoneNumber, u.Email, u.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<UserSummary>> FindUsersAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var ids = userIds.Distinct().ToList();

        // Every account has exactly one role (RoleAssignment), so the left joins yield one row per user.
        return await (
                from u in db.Users.AsNoTracking()
                where ids.Contains(u.Id)
                join ur in db.UserRoles on u.Id equals ur.UserId into userRoles
                from ur in userRoles.DefaultIfEmpty()
                join r in db.Roles on ur.RoleId equals r.Id into roles
                from r in roles.DefaultIfEmpty()
                select new UserSummary(u.Id, u.FullName, u.PhoneNumber, u.Email, r.Name, u.IsActive))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Maps the module's licence group onto the contract's (same members, same order).</summary>
    internal static DriverLicenceClass ToContract(LicenceClass licenceClass) => licenceClass switch
    {
        LicenceClass.Light => DriverLicenceClass.Light,
        LicenceClass.LightLorry => DriverLicenceClass.LightLorry,
        LicenceClass.Heavy => DriverLicenceClass.Heavy,
        LicenceClass.HeavyTrailer => DriverLicenceClass.HeavyTrailer,
        _ => throw new ArgumentOutOfRangeException(nameof(licenceClass), licenceClass, "Unknown licence class."),
    };

    private IQueryable<DriverWithUser> Drivers() =>
        from d in db.Drivers.AsNoTracking()
        join u in db.Users.AsNoTracking() on d.UserId equals u.Id
        select new DriverWithUser { Driver = d, User = u };

    private IQueryable<ApplicationUser> Mechanics() =>
        from m in db.Mechanics.AsNoTracking()
        join u in db.Users.AsNoTracking() on m.UserId equals u.Id
        select u;

    private sealed class DriverWithUser
    {
        public required Driver Driver { get; init; }

        public required ApplicationUser User { get; init; }
    }
}
