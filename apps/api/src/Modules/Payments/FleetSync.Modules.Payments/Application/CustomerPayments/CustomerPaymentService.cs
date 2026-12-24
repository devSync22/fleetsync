using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Payments.Application.CustomerPayments;

/// <summary>
/// The result page's status and Payment history (use case "View Payment History"), for the caller's company only.
/// Read-only: no tracking.
/// </summary>
internal sealed class CustomerPaymentService(PaymentsDbContext db, TimeProvider clock)
{
    public async Task<Result<PaymentStatusResponse>> GetAsync(
        PayingCustomer customer, string paymentNumber, CancellationToken cancellationToken)
    {
        var normalized = paymentNumber.Trim().ToUpperInvariant();

        // Ownership in the query: another company's payment is simply not found.
        var payment = await db.Payments.AsNoTracking()
            .SingleOrDefaultAsync(p => p.PaymentNumber == normalized && p.CustomerCompanyId == customer.CompanyId, cancellationToken);
        if (payment is null)
        {
            return PaymentErrors.NotFound(normalized);
        }

        return new PaymentStatusResponse(
            payment.PaymentNumber,
            payment.OrderNumber,
            payment.Status,
            payment.Amount,
            payment.Currency,
            payment.Method,
            payment.CardLast4,
            payment.PayHerePaymentId,
            PaymentViews.FailureReason(payment.Status, payment.StatusMessage),
            payment.CreatedAt,
            payment.CompletedAt,
            payment.QuotationValidUntil,
            await db.Invoices.AsNoTracking()
                .Where(i => i.PaymentId == payment.Id)
                .Select(i => i.InvoiceNumber)
                .SingleOrDefaultAsync(cancellationToken));
    }

    public async Task<PaymentHistoryResponse> ListAsync(
        PayingCustomer customer, PaymentHistoryQuery query, CancellationToken cancellationToken)
    {
        var today = LocalTime.Today(clock);
        var mine = db.Payments.AsNoTracking().Where(p => p.CustomerCompanyId == customer.CompanyId);

        var statuses = PaymentHistoryStatuses.Statuses(query.StatusOrDefault);
        var from = PaymentHistoryPeriods.From(query.PeriodOrDefault, today);
        var listed = mine.Where(p => statuses.Contains(p.Status) && p.CreatedAt >= from);

        var total = await listed.CountAsync(cancellationToken);
        var rows = await listed
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.PaymentNumber)
            .Skip((query.PageOrDefault - 1) * query.PageSizeOrDefault)
            .Take(query.PageSizeOrDefault)
            .ToListAsync(cancellationToken);

        var paymentIds = rows.Select(p => p.Id).ToList();
        var invoiceNumbers = await db.Invoices.AsNoTracking()
            .Where(i => paymentIds.Contains(i.PaymentId))
            .ToDictionaryAsync(i => i.PaymentId, i => i.InvoiceNumber, cancellationToken);

        var items = rows.Select(p => new PaymentHistoryItem(
                p.PaymentNumber,
                p.OrderNumber,
                p.CreatedAt,
                p.CompletedAt,
                p.PickupCity,
                p.DestinationCity,
                p.Amount,
                PaymentHistoryStatuses.Of(p.Status),
                p.PayHerePaymentId,
                PaymentViews.FailureReason(p.Status, p.StatusMessage),
                invoiceNumbers.GetValueOrDefault(p.Id)))
            .ToList();

        var kpis = await KpisAsync(mine, today, cancellationToken);
        return new PaymentHistoryResponse(items, query.PageOrDefault, query.PageSizeOrDefault, total, kpis);
    }

    /// <summary>The KPI cards over all of the company's payments (succeeded and failed ones by their completion time).</summary>
    private static async Task<PaymentKpis> KpisAsync(
        IQueryable<Payment> mine, DateOnly today, CancellationToken cancellationToken)
    {
        var (monthStart, yearStart) = PaymentHistoryPeriods.KpiBounds(today);

        var paidThisYear = await mine
            .Where(p => p.Status == PaymentStatus.Succeeded && p.CompletedAt >= yearStart)
            .Select(p => new { p.Amount, p.OrderId, p.CompletedAt })
            .ToListAsync(cancellationToken);
        var paidThisMonth = paidThisYear.Where(p => p.CompletedAt >= monthStart).ToList();

        var failedThisMonth = await mine
            .CountAsync(p => p.Status == PaymentStatus.Failed && p.CompletedAt >= monthStart, cancellationToken);

        var last = await mine
            .Where(p => p.Status == PaymentStatus.Succeeded && p.CompletedAt != null)
            .OrderByDescending(p => p.CompletedAt)
            .Select(p => new LastPayment(p.Amount, p.OrderNumber, p.CompletedAt!.Value))
            .FirstOrDefaultAsync(cancellationToken);

        return new PaymentKpis(
            new AmountAndCount(paidThisMonth.Sum(p => p.Amount), paidThisMonth.Count),
            last,
            failedThisMonth,
            new AmountAndOrders(paidThisYear.Sum(p => p.Amount), paidThisYear.Select(p => p.OrderId).Distinct().Count()));
    }
}
