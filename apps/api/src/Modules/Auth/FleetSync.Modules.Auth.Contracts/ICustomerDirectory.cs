namespace FleetSync.Modules.Auth.Contracts;

/// <summary>
/// Read-only view of customer accounts for other modules. The Orders module uses it to find the signed-in
/// customer's company (every customer query is scoped to it) and to copy the contact details onto a new order.
/// Other modules never read the identity tables directly (ADR-0002).
/// </summary>
public interface ICustomerDirectory
{
    /// <summary>
    /// The customer account with this id, active or not (check <see cref="CustomerProfile.IsActive"/>);
    /// null if the user doesn't exist or isn't a customer.
    /// </summary>
    Task<CustomerProfile?> FindCustomerAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>A customer account and the company it belongs to.</summary>
/// <param name="UserId">The account id (JWT "sub").</param>
/// <param name="FullName">As entered at registration.</param>
/// <param name="Email">Sign-in email.</param>
/// <param name="Phone">Mobile number, if the account has one.</param>
/// <param name="IsActive">False when a Fleet Administrator has deactivated the account.</param>
/// <param name="CompanyId">The customer's company; null if the account has none (DI-04 expects exactly one).</param>
/// <param name="CompanyName">The company's registered name; null when <paramref name="CompanyId"/> is null.</param>
public sealed record CustomerProfile(
    Guid UserId,
    string FullName,
    string Email,
    string? Phone,
    bool IsActive,
    Guid? CompanyId,
    string? CompanyName);
