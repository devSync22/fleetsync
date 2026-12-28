using FleetSync.Modules.Payments.Contracts;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>The Payments side of <see cref="IInvoiceLookup"/>: read-only, scoped to the company.</summary>
internal sealed class InvoiceLookup(PaymentsDbContext db) : IInvoiceLookup
{
    public async Task<IReadOnlyDictionary<Guid, string>> FindNumbersByOrderAsync(
        Guid customerCompanyId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default)
    {
        if (orderIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await db.Invoices.AsNoTracking()
            .Where(i => i.CustomerCompanyId == customerCompanyId && orderIds.Contains(i.OrderId))
            .ToDictionaryAsync(i => i.OrderId, i => i.InvoiceNumber, cancellationToken);
    }
}
