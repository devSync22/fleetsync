namespace FleetSync.Modules.Email.Application;

/// <summary>
/// An expected failure, returned instead of thrown; the endpoints turn it into Problem Details with "errorCode"
/// (docs/design/email-module-plan.md §9). <see cref="FieldErrors"/> set = a 400 validation problem.
/// </summary>
internal sealed record EmailError(
    string Code,
    int StatusCode,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);

internal static class EmailErrors
{
    public static readonly EmailError NotFound = new(
        "email.not_found", 404, "Email not found", "No email delivery log exists with that id.");

    public static readonly EmailError CannotRetry = new(
        "email.cannot_retry", 409, "Email cannot be retried", "Only failed or cancelled emails can be retried.");

    public static readonly EmailError CannotCancel = new(
        "email.cannot_cancel", 409, "Email cannot be cancelled", "Emails that are already sent, failed, or cancelled cannot be cancelled.");

    public static readonly EmailError TransportDisabled = new(
        "email.transport_disabled", 503, "Email transport unavailable", "The email transport is not configured.");

    public static EmailError Validation(string field, string message) => new(
        "validation_failed", 400, "Some fields need attention", message, new Dictionary<string, string[]> { [field] = [message] });

    public static EmailError Validation(IReadOnlyDictionary<string, string[]> fieldErrors) => new(
        "validation_failed", 400, "Some fields need attention", "One or more validation errors occurred.", fieldErrors);
}
