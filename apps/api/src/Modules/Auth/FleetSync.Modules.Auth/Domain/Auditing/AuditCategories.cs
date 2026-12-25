namespace FleetSync.Modules.Auth.Domain.Auditing;

/// <summary>
/// Groups audit actions into the categories the audit screens filter by, and says which
/// actions record a failure. Worked out from the action name, so nothing extra is stored.
/// Serialized in the API as "sign-in", "applications", "accounts", "profile-changes", "other".
/// </summary>
internal static class AuditCategories
{
    public const string SignIn = "sign-in";
    public const string Applications = "applications";
    public const string Accounts = "accounts";
    public const string ProfileChanges = "profile-changes";

    /// <summary>Actions this module doesn't know (e.g. written by a future module).</summary>
    public const string Other = "other";

    /// <summary>The known categories, for validation messages and filters.</summary>
    public static readonly IReadOnlyList<string> All = [SignIn, Applications, Accounts, ProfileChanges];

    private static readonly Dictionary<string, string[]> ActionsByCategory = new()
    {
        [SignIn] =
        [
            AuditActions.Login, AuditActions.LoginFailed, AuditActions.LockedOut, AuditActions.Logout,
            AuditActions.RefreshTokenReuse, AuditActions.PasswordResetRequested, AuditActions.PasswordReset,
            AuditActions.PasswordChanged,
        ],
        [Applications] =
        [
            AuditActions.ApplicationSubmitted, AuditActions.EmailVerified, AuditActions.ApplicationApproved,
            AuditActions.ApplicationRejected, AuditActions.AccountActivated,
        ],
        [Accounts] =
        [
            AuditActions.AccountDeactivated, AuditActions.AccountReactivated, AuditActions.StaffAccountCreated,
            AuditActions.RoleChanged,
        ],
        [ProfileChanges] =
        [
            AuditActions.ProfileChangeRequested, AuditActions.ProfileChangeApproved, AuditActions.ProfileChangeRejected,
        ],
    };

    /// <summary>Actions that record something going wrong (shown as "Failed").</summary>
    public static readonly IReadOnlyList<string> FailureActions =
        [AuditActions.LoginFailed, AuditActions.LockedOut, AuditActions.RefreshTokenReuse];

    /// <summary>The actions in a category (empty for an unknown one).</summary>
    public static IReadOnlyList<string> ActionsIn(string category) =>
        ActionsByCategory.TryGetValue(category, out var actions) ? actions : [];

    public static string Of(string action) =>
        ActionsByCategory.FirstOrDefault(pair => pair.Value.Contains(action)).Key ?? Other;

    public static bool IsFailure(string action) => FailureActions.Contains(action);
}
