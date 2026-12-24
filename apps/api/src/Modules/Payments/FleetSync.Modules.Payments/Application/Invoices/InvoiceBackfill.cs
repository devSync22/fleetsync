using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>
/// Once at startup (in the background, so it never delays the API), issues the invoices missing for payments that
/// already succeeded: those paid before invoices existed, or whose invoice failed after the notify. Repeatable: payments
/// with an invoice are skipped. Turned off with <c>Payments:Invoice:BackfillOnStartup = false</c>. A failure (for example
/// the database not migrated yet) is logged and never stops the API.
/// </summary>
internal sealed partial class InvoiceBackfill(
    IServiceScopeFactory scopes, IOptions<InvoiceOptions> options, ILogger<InvoiceBackfill> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.BackfillOnStartup)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var issued = await scope.ServiceProvider.GetRequiredService<InvoiceIssuer>().IssueMissingAsync(stoppingToken);
            if (issued > 0)
            {
                LogBackfilled(issued);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception exception)
        {
            LogBackfillFailed(exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Issued {Count} missing invoice(s) for payments that had already succeeded.")]
    private partial void LogBackfilled(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The invoice backfill failed; it runs again at the next startup.")]
    private partial void LogBackfillFailed(Exception exception);
}
