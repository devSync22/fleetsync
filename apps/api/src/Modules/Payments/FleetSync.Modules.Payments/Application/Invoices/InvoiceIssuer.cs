using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>
/// Issues the invoice for a succeeded payment (payments-module-plan.md, "As built (invoices)"). Idempotent: an existing
/// invoice for the payment is returned as it is, and if two callers race, the unique indexes on the payment and the order
/// let only one insert win; the other gets the winner's invoice. Used by <see cref="InvoiceOnPaymentSucceeded"/> after
/// a notify and by <see cref="InvoiceBackfill"/> at startup.
/// </summary>
internal sealed partial class InvoiceIssuer(
    PaymentsDbContext db,
    IInvoiceNumbers numbers,
    IOrdersForPayments orders,
    TimeProvider clock,
    ILogger<InvoiceIssuer> logger)
{
    /// <summary>The payment's invoice, issuing it if needed; null when the payment doesn't get one (not paid, refund case…).</summary>
    public async Task<Invoice?> IssueAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is null)
        {
            return null;
        }

        var existing = await FindAsync(payment, cancellationToken);
        switch (InvoiceRules.Decide(payment, existing?.PaymentId == payment.Id, existing is not null))
        {
            case InvoiceDecision.AlreadyIssued:
                return existing!.PaymentId == payment.Id ? existing : null;
            case InvoiceDecision.NotPaid:
                return null;
            case InvoiceDecision.OrderNotRecorded:
                LogNoInvoiceForRefundCase(payment.PaymentNumber, payment.OrderNumber);
                return null;
        }

        var order = await orders.GetInvoiceDetailsAsync(payment.OrderId, cancellationToken);
        if (order is null)
        {
            LogOrderDetailsMissing(payment.PaymentNumber, payment.OrderNumber);
            return null;
        }

        var lines = InvoiceRules.Lines(order.Lines, payment.Amount);
        if (lines is null)
        {
            LogLinesDontAddUp(payment.PaymentNumber, payment.OrderNumber, order.QuotationTotal, payment.Amount);
            return null;
        }

        var number = await numbers.NextAsync(payment.CompletedAt!.Value, cancellationToken);
        var invoice = Invoice.Issue(number, payment, InvoiceRules.Source(order), lines, clock.GetUtcNow());
        db.Invoices.Add(invoice);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                                                  { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another caller issued it first: use theirs (this number is skipped).
            db.ChangeTracker.Clear();
            return await db.Invoices.AsNoTracking().Include(i => i.Lines)
                .SingleOrDefaultAsync(i => i.PaymentId == payment.Id, cancellationToken);
        }

        LogIssued(invoice.InvoiceNumber, payment.PaymentNumber, payment.OrderNumber);
        return invoice;
    }

    /// <summary>
    /// Issues every missing invoice: succeeded payments whose order recorded them and that have none yet. Returns how
    /// many were issued. Safe to run again: issued ones are skipped.
    /// </summary>
    public async Task<int> IssueMissingAsync(CancellationToken cancellationToken)
    {
        var missing = await db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Succeeded && p.OrderRecorded && p.CompletedAt != null)
            .Where(p => !db.Invoices.Any(i => i.PaymentId == p.Id || i.OrderId == p.OrderId))
            .OrderBy(p => p.CompletedAt)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        var issued = 0;
        foreach (var paymentId in missing)
        {
            db.ChangeTracker.Clear();
            if (await IssueAsync(paymentId, cancellationToken) is not null)
            {
                issued++;
            }
        }

        return issued;
    }

    private Task<Invoice?> FindAsync(Payment payment, CancellationToken cancellationToken) =>
        db.Invoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.PaymentId == payment.Id || i.OrderId == payment.OrderId)
            .OrderByDescending(i => i.PaymentId == payment.Id)
            .FirstOrDefaultAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Invoice {InvoiceNumber} issued for payment {PaymentNumber} (order {OrderNumber}).")]
    private partial void LogIssued(string invoiceNumber, string paymentNumber, string orderNumber);

    [LoggerMessage(Level = LogLevel.Information, Message = "No invoice for payment {PaymentNumber}: order {OrderNumber} didn't record it (refund case).")]
    private partial void LogNoInvoiceForRefundCase(string paymentNumber, string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No invoice for payment {PaymentNumber}: order {OrderNumber} has no accepted quotation.")]
    private partial void LogOrderDetailsMissing(string paymentNumber, string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No invoice for payment {PaymentNumber}: order {OrderNumber}'s quotation lines ({QuotationTotal}) don't add up to the amount paid ({Paid}).")]
    private partial void LogLinesDontAddUp(string paymentNumber, string orderNumber, decimal quotationTotal, decimal paid);
}
