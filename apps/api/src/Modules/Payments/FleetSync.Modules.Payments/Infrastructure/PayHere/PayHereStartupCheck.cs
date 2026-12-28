using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Infrastructure.PayHere;

/// <summary>
/// Logs one warning at startup when the PayHere merchant id and secret are not set, so a host running with Payments
/// disabled is easy to spot (payments-module-plan.md §7.3). Names the settings, never a value.
/// </summary>
internal sealed partial class PayHereStartupCheck(
    IOptions<PayHereOptions> payHere,
    IHostEnvironment environment,
    ILogger<PayHereStartupCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!payHere.Value.IsConfigured)
        {
            LogDisabled(logger, environment.EnvironmentName);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Payments is disabled in {Environment}: Payments:PayHere:MerchantId and Payments:PayHere:MerchantSecret " +
                  "are not set (environment variables Payments__PayHere__MerchantId and Payments__PayHere__MerchantSecret). " +
                  "Checkout answers 503 payments.gateway_unavailable and PayHere notifies are recorded as rejected.")]
    private static partial void LogDisabled(ILogger logger, string environment);
}
