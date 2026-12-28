using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Payments.Infrastructure.Persistence;

/// <summary>
/// Hands out invoice numbers ("INV-2026-000001") from their own PostgreSQL sequence, so two invoices never share one.
/// The year is the Sri Lankan year of the payment the invoice is for (its issued date). A number taken by an invoice
/// that is then not saved (a lost race) is skipped, so the sequence can have gaps.
/// </summary>
internal interface IInvoiceNumbers
{
    Task<string> NextAsync(DateTimeOffset issuedAt, CancellationToken cancellationToken);
}

internal sealed class InvoiceNumbers(PaymentsDbContext db) : IInvoiceNumbers
{
    // Built only from constants (sequence names can't be SQL parameters), so nothing user-supplied reaches the SQL.
    private const string NextValueSql =
        "SELECT nextval('" + PaymentsDbContext.Schema + "." + PaymentsDbContext.InvoiceNumberSequence + "') AS \"Value\"";

    public async Task<string> NextAsync(DateTimeOffset issuedAt, CancellationToken cancellationToken) =>
        InvoiceRules.Format(YearOf(issuedAt), await db.Database.SqlQueryRaw<long>(NextValueSql).SingleAsync(cancellationToken));

    /// <summary>The Sri Lankan year of the payment: 31 Dec 2026 19:00 UTC is already 2027 in Colombo.</summary>
    public static int YearOf(DateTimeOffset issuedAt) => LocalTime.DateOf(issuedAt).Year;
}
