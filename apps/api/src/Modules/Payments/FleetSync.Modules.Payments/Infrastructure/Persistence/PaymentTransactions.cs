using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FleetSync.Modules.Payments.Infrastructure.Persistence;

/// <summary>
/// Runs a payment change and the matching order change in <b>one database transaction</b> (payments-module-plan.md
/// §6.1), the same way <c>TripTransactions</c> does for Trips. The work gets the open transaction to pass to
/// <c>IOrdersForPayments.RecordPaymentAsync</c>; it commits only when <paramref name="commit"/> says the whole result
/// succeeded, and everything is rolled back otherwise, including when the work throws.
/// </summary>
internal sealed class PaymentTransactions(PaymentsDbContext db)
{
    public async Task<T> RunAsync<T>(
        Func<DbTransaction, Task<T>> work, Func<T, bool> commit, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var result = await work(transaction.GetDbTransaction());
        if (commit(result))
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);

            // The tracked attempt no longer matches the database; nothing in this request may save it by accident.
            db.ChangeTracker.Clear();
        }

        return result;
    }
}
