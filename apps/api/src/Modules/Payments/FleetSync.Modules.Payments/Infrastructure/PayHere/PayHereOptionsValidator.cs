using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Infrastructure.PayHere;

/// <summary>
/// Checks the PayHere settings at startup (payments-module-plan.md §7.3). Leaving <b>both</b> the merchant id and secret
/// empty is valid in every environment, Production included: Payments is then disabled (checkout answers 503
/// <c>payments.gateway_unavailable</c>, notify records every call as rejected) and <see cref="PayHereStartupCheck"/>
/// logs one warning. Settings that <i>are</i> given must be complete and correct, or the API refuses to start: both id
/// and secret, a numeric merchant id, and in Production an https notify URL. Messages name the setting, never its value.
/// </summary>
internal sealed class PayHereOptionsValidator(IHostEnvironment environment) : IValidateOptions<PayHereOptions>
{
    public ValidateOptionsResult Validate(string? name, PayHereOptions options)
    {
        var hasId = !string.IsNullOrWhiteSpace(options.MerchantId);
        var hasSecret = !string.IsNullOrWhiteSpace(options.MerchantSecret);

        if (!hasId && !hasSecret)
        {
            // Payments disabled; PayHereStartupCheck says so in the log.
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();

        if (hasId != hasSecret)
        {
            failures.Add(
                "Set both Payments:PayHere:MerchantId and Payments:PayHere:MerchantSecret, or neither " +
                "(neither disables Payments). Use dotnet user-secrets in FleetSync.Api locally and the environment " +
                "variables Payments__PayHere__MerchantId and Payments__PayHere__MerchantSecret on the VMs.");
        }

        if (hasId && !options.MerchantId.Trim().All(char.IsAsciiDigit))
        {
            failures.Add("Payments:PayHere:MerchantId must contain digits only (PayHere's merchant id, e.g. 1211149).");
        }

        if (environment.IsProduction()
            && !(Uri.TryCreate(options.NotifyUrl, UriKind.Absolute, out var notify) && notify.Scheme == Uri.UriSchemeHttps))
        {
            failures.Add("Payments:PayHere:NotifyUrl must be an absolute https URL in Production.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
