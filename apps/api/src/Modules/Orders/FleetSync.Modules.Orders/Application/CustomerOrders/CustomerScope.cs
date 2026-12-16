using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>
/// The signed-in customer as the customer endpoints see them: who they are, which company every query is scoped to,
/// and the contact details a new order is placed with.
/// </summary>
/// <param name="UserId">The account id (JWT "sub").</param>
/// <param name="CompanyId">The caller's company: every customer query filters by it (never taken from the request).</param>
/// <param name="Snapshot">Company name plus the user's own name, phone and email, copied onto a new order.</param>
internal sealed record CustomerContext(Guid UserId, Guid CompanyId, CustomerSnapshot Snapshot);

/// <summary>
/// Resolves the signed-in customer once per request through the Auth module's <see cref="ICustomerDirectory"/>
/// (no token or claim changes). No customer record, no company or a deactivated account is a 403
/// <c>orders.customer_profile_missing</c> (DI-04: a customer belongs to exactly one company).
/// </summary>
internal sealed class CustomerScope(ICustomerDirectory customers)
{
    public async Task<Result<CustomerContext>> ResolveAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await customers.FindCustomerAsync(userId, cancellationToken);
        if (profile is not { IsActive: true, CompanyId: { } companyId, CompanyName: { } companyName })
        {
            return OrderErrors.CustomerProfileMissing();
        }

        // Contacts share the company: the order shows the company and the person who placed it.
        var snapshot = new CustomerSnapshot(companyName, profile.FullName, profile.Phone, profile.Email);
        return new CustomerContext(profile.UserId, companyId, snapshot);
    }
}
