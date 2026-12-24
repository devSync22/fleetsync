using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Orders.Infrastructure.Expiry;

/// <summary>
/// One run of the quotation expiry job (DI-46): every order still Quoted whose current quotation is past its validity
/// is expired through <see cref="TransportOrder.ExpireQuotation"/>, which closes it and writes the history event; the
/// save publishes <c>OrderStatusChanged</c> (DI-45) like any other status change.
/// <para>
/// Safe with several API instances: a run holds a PostgreSQL session advisory lock, so only one instance works at a
/// time and the others skip that tick. Safe against a customer answering at the same moment: each order is saved on its
/// own and the order's row version (xmin) lets exactly one change win; a lost save is skipped.
/// </para>
/// </summary>
internal sealed partial class QuotationExpiryRunner(
    OrdersDbContext db,
    IOptions<OrdersOptions> options,
    TimeProvider clock,
    ILogger<QuotationExpiryRunner> logger)
{
    /// <summary>The advisory lock key for this job (any fixed bigint; unique among the app's advisory locks).</summary>
    internal const long LockKey = 0x4F52_4451_4558_5031; // "ORDQEXP1"

    /// <summary>Expires what is due and returns how many orders were expired; 0 when another instance holds the lock.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        // A session lock lives on one connection, so keep the context's connection open for the whole run.
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var locked = await db.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_lock({LockKey}) AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (!locked)
            {
                LogSkipped();
                return 0;
            }

            try
            {
                return await ExpireDueAsync(cancellationToken);
            }
            finally
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({LockKey})", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<int> ExpireDueAsync(CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, options.Value.QuotationExpiry.BatchSize);
        var expired = 0;

        while (true)
        {
            var now = StoredTime.Now(clock);
            var due = await db.Orders
                .AsNoTracking()
                .Where(o => o.Status == OrderStatus.Quoted
                    && o.Quotations.Any(q => q.Status == QuotationStatus.Sent && q.ValidUntil <= now))
                .OrderBy(o => o.CreatedAt)
                .Select(o => o.Id)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            var expiredInBatch = 0;
            foreach (var orderId in due)
            {
                if (await ExpireAsync(orderId, now, cancellationToken))
                {
                    expiredInBatch++;
                }
            }

            expired += expiredInBatch;

            // Stop when the batch wasn't full, or when nothing could be expired (only lost races left: next tick).
            if (due.Count < batchSize || expiredInBatch == 0)
            {
                break;
            }
        }

        if (expired > 0)
        {
            LogExpired(expired);
        }

        return expired;
    }

    /// <summary>Expires one order if it is still due; false when it no longer is or another change won the race.</summary>
    private async Task<bool> ExpireAsync(Guid orderId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var order = await db.Orders.Include(o => o.Quotations).SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is not { Status: OrderStatus.Quoted, CurrentQuotation: { Status: QuotationStatus.Sent } quotation }
            || !quotation.IsExpiredAt(now))
        {
            return false;
        }

        order.ExpireQuotation(now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // The customer answered (or viewed) this order at the same moment; the next tick looks again.
            LogLostRace(order.OrderNumber);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Expired {Count} fare quotations past their validity.")]
    private partial void LogExpired(int count);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Quotation expiry skipped: another instance is running it.")]
    private partial void LogSkipped();

    [LoggerMessage(Level = LogLevel.Debug, Message = "{OrderNumber} changed while being expired; it is checked again next run.")]
    private partial void LogLostRace(string orderNumber);
}
