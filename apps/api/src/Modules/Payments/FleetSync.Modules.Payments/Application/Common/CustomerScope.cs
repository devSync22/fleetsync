using FleetSync.Modules.Auth.Contracts;

namespace FleetSync.Modules.Payments.Application.Common;

/// <summary>
/// The signed-in customer as the payment endpoints see them. <see cref="CompanyId"/> scopes every query; it never
/// comes from the request. Name, email and phone are PayHere's billing contact (plan §13, question 5 default).
/// </summary>
internal sealed record PayingCustomer(Guid UserId, Guid CompanyId, string FullName, string Email, string? Phone);

/// <summary>
/// Resolves the signed-in customer through the Auth module's <see cref="ICustomerDirectory"/>, like the Orders
/// customer endpoints: no customer record, no company or a deactivated account is a 403
/// <c>orders.customer_profile_missing</c>.
/// </summary>
internal sealed class CustomerScope(ICustomerDirectory customers)
{
    public async Task<Result<PayingCustomer>> ResolveAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await customers.FindCustomerAsync(userId, cancellationToken);
        if (profile is not { IsActive: true, CompanyId: { } companyId })
        {
            return PaymentErrors.CustomerProfileMissing();
        }

        return new PayingCustomer(profile.UserId, companyId, profile.FullName, profile.Email, profile.Phone);
    }
}
