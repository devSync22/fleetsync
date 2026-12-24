using FleetSync.Modules.Payments.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Payments.Infrastructure.Persistence;

/// <summary>Hands out payment numbers ("PAY-2026-000123") from a PostgreSQL sequence, so two checkouts never share one.</summary>
internal interface IPaymentNumbers
{
    Task<string> NextAsync(CancellationToken cancellationToken);
}

internal sealed class PaymentNumbers(PaymentsDbContext db, TimeProvider clock) : IPaymentNumbers
{
    // Built only from constants (sequence names can't be SQL parameters), so nothing user-supplied reaches the SQL.
    private const string NextValueSql =
        "SELECT nextval('" + PaymentsDbContext.Schema + "." + PaymentsDbContext.PaymentNumberSequence + "') AS \"Value\"";

    public async Task<string> NextAsync(CancellationToken cancellationToken) =>
        Format(LocalTime.Today(clock).Year, await db.Database.SqlQueryRaw<long>(NextValueSql).SingleAsync(cancellationToken));

    /// <summary>"PAY-2026-000123": the Sri Lankan year and the sequence number, at least six digits.</summary>
    public static string Format(int year, long number) => $"PAY-{year}-{number:D6}";
}
