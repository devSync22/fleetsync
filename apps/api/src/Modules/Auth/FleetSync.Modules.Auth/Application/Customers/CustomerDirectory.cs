using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Auth.Application.Customers;

/// <summary>
/// Read-only customer lookups for other modules (<see cref="ICustomerDirectory"/>). Joins the CUSTOMER subtype row
/// with the Identity user (name, email, phone, active flag) and the customer's company. Nothing here changes data.
/// </summary>
internal sealed class CustomerDirectory(AuthDbContext db) : ICustomerDirectory
{
    public Task<CustomerProfile?> FindCustomerAsync(Guid userId, CancellationToken cancellationToken = default) =>
        (from c in db.Customers.AsNoTracking()
         join u in db.Users.AsNoTracking() on c.UserId equals u.Id
         join co in db.CustomerCompanies.AsNoTracking() on c.CompanyId equals (Guid?)co.Id into companies
         from co in companies.DefaultIfEmpty()
         where c.UserId == userId
         select new CustomerProfile(
             u.Id,
             u.FullName,
             u.Email ?? string.Empty,
             u.PhoneNumber,
             u.IsActive,
             co == null ? null : co.Id,
             co == null ? null : co.CompanyName))
        .SingleOrDefaultAsync(cancellationToken);
}
