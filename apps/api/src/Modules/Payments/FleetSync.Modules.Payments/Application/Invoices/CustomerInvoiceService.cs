using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.Invoices;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>An invoice as a downloadable file.</summary>
internal sealed record InvoiceFile(string FileName, string ContentType, byte[] Content);

/// <summary>The customer's invoice download, for the caller's company only (another company's invoice is not found).</summary>
internal sealed class CustomerInvoiceService(PaymentsDbContext db, IOptionsSnapshot<InvoiceOptions> options)
{
    public async Task<Result<InvoiceFile>> GetPdfAsync(
        PayingCustomer customer, string invoiceNumber, CancellationToken cancellationToken)
    {
        var normalized = invoiceNumber.Trim().ToUpperInvariant();

        // Ownership in the query.
        var invoice = await db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .SingleOrDefaultAsync(
                i => i.InvoiceNumber == normalized && i.CustomerCompanyId == customer.CompanyId, cancellationToken);
        if (invoice is null)
        {
            return PaymentErrors.InvoiceNotFound(normalized);
        }

        return new InvoiceFile(
            InvoiceRules.FileName(invoice.InvoiceNumber),
            InvoicePdf.ContentType,
            InvoicePdf.Render(invoice, options.Value));
    }
}
