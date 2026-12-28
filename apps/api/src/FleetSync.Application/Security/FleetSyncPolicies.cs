namespace FleetSync.Application.Security;

/// <summary>
/// Authorization policies shared by every module (apps/api/CLAUDE.md, API rules). The host registers them with
/// their role lists; modules only refer to the names. Add a policy here when the team agrees its role list.
/// </summary>
public static class FleetSyncPolicies
{
    /// <summary>
    /// Day-to-day operations: orders, quotations, trips, availability. Operational Coordinators only
    /// (Orders module plan §5, agreed 2026-11-17).
    /// </summary>
    public const string RequireOperations = "RequireOperations";

    /// <summary>The driver's own trips and profile (auth contract role list; trips-driver-module-plan.md §4).</summary>
    public const string RequireDriver = "RequireDriver";

    /// <summary>
    /// A customer's own company's records: placing orders, My orders, order details. Customers only
    /// (auth contract role list; Orders module plan, customer slice 1).
    /// </summary>
    public const string RequireCustomer = "RequireCustomer";

    /// <summary>
    /// Fleet administration: user approvals, role administration, and email delivery management
    /// (DI-01, DI-02, docs/design/email-module-plan.md §8). Fleet Administrators only.
    /// </summary>
    public const string RequireFleetAdministrator = "RequireFleetAdministrator";
}
