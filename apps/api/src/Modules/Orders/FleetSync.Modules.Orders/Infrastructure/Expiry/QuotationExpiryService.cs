using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Orders.Infrastructure.Expiry;

/// <summary>
/// Runs <see cref="QuotationExpiryRunner"/> once at start-up and then every
/// <see cref="QuotationExpiryOptions.IntervalSeconds"/> (default 60), in every environment unless
/// <c>Orders:QuotationExpiry:Enabled</c> is false. Reads and answers already treat a past-due quotation as expired,
/// so the interval only decides how soon the order is closed, its history written and Chat told.
/// </summary>
internal sealed partial class QuotationExpiryService(
    IServiceScopeFactory scopes,
    IOptions<OrdersOptions> options,
    TimeProvider clock,
    ILogger<QuotationExpiryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value.QuotationExpiry;
        if (!settings.Enabled)
        {
            return;
        }

        await RunAsync(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, settings.IntervalSeconds)), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<QuotationExpiryRunner>().RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
        catch (Exception exception)
        {
            // Usually the orders migration isn't applied yet or the database is unreachable; try again next tick.
            LogRunFailed(exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Quotation expiry run failed; it runs again on the next tick.")]
    private partial void LogRunFailed(Exception exception);
}
