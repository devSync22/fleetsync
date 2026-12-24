using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Infrastructure.PayHere;

/// <summary>
/// Checks the PayHere settings at startup (payments-module-plan.md §7.3). Production refuses to start without the
/// merchant id and secret. Other environments may leave both empty, so developers without a PayHere account can still
/// run the API (checkout will answer 503 <c>payments.gateway_unavailable</c> once it exists). Messages name the
/// setting, never its value.
/// </summary>
internal sealed class PayHereOptionsValidator(IHostEnvironment environment) : IValidateOptions<PayHereOptions>
{
    public ValidateOptionsResult Validate(string? name, PayHereOptions options)
    {
        var hasId = !string.IsNullOrWhiteSpace(options.MerchantId);
        var hasSecret = !string.IsNullOrWhiteSpace(options.MerchantSecret);
        var failures = new List<string>();

        if (environment.IsProduction() && !(hasId && hasSecret))
        {
            failures.Add(
                "Payments:PayHere:MerchantId and Payments:PayHere:MerchantSecret must be set in Production " +
                "(environment variables Payments__PayHere__MerchantId and Payments__PayHere__MerchantSecret).");
        }
        else if (hasId != hasSecret)
        {
            failures.Add(
                "Set both Payments:PayHere:MerchantId and Payments:PayHere:MerchantSecret, or neither. " +
                "Use dotnet user-secrets in FleetSync.Api for local development.");
        }

        if (hasId && !options.MerchantId.Trim().All(char.IsAsciiDigit))
        {
            failures.Add("Payments:PayHere:MerchantId must contain digits only (PayHere's merchant id, e.g. 1211149).");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
