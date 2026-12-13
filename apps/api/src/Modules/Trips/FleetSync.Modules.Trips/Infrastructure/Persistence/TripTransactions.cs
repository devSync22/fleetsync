using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FleetSync.Modules.Trips.Infrastructure.Persistence;

/// <summary>
/// Runs a trip change and the matching change in another module (Orders, Fleet) in <b>one database transaction</b>
/// (trips-availability-plan.md §6). The work gets the open transaction to pass to <c>IOrdersForTrips</c> or
/// <c>IOdometerRecorder</c>; it commits only when <paramref name="commit"/> says the whole result succeeded, and
/// everything is rolled back otherwise, including when the work throws.
/// </summary>
internal sealed class TripTransactions(TripsDbContext db)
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

            // The tracked trip no longer matches the database; nothing in this request may save it by accident.
            db.ChangeTracker.Clear();
        }

        return result;
    }
}
