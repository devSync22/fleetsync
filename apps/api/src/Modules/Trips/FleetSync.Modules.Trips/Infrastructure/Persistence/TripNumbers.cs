using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Infrastructure.Persistence;

/// <summary>Hands out trip numbers ("TRP-2300", "TRP-2301"…) from a PostgreSQL sequence, so two coordinators never get the same one.</summary>
internal interface ITripNumbers
{
    Task<string> NextAsync(CancellationToken cancellationToken);
}

internal sealed class TripNumbers(TripsDbContext db) : ITripNumbers
{
    // Built only from constants (sequence names can't be SQL parameters), so nothing user-supplied reaches the SQL.
    private const string NextValueSql =
        "SELECT nextval('" + TripsDbContext.Schema + "." + TripsDbContext.TripNumberSequence + "') AS \"Value\"";

    public async Task<string> NextAsync(CancellationToken cancellationToken) =>
        Format(await db.Database.SqlQueryRaw<long>(NextValueSql).SingleAsync(cancellationToken));

    /// <summary>"TRP-2300".</summary>
    public static string Format(long number) => $"TRP-{number}";
}
