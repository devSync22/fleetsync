using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.CustomerQuotations;

/// <summary>
/// Use cases "View Fare Quotation", "Accept Fare Quotation" and "Decline Fare Quotation" for the customer's company.
/// Answers go through the order's own methods (plan §2), and the order's row version (xmin) settles a race with the
/// expiry job or another tab: the loser reloads once and gets the answer that now applies.
/// </summary>
internal sealed class CustomerQuotationService(OrdersDbContext db, IStaffDirectory staff, TimeProvider clock)
{
    /// <summary>Quotations are prepared by Operational Coordinators only.</summary>
    public const string SenderRole = "Operational Coordinator";

    /// <summary>The current quotation; opening it counts as a view while it can still be answered.</summary>
    public async Task<Result<CustomerQuotationDetailResponse>> GetAsync(
        Guid companyId, string orderNumber, CancellationToken cancellationToken)
    {
        var order = await FindAsync(companyId, orderNumber, cancellationToken);
        if (order is null)
        {
            return OrderErrors.NotFound(orderNumber);
        }

        if (order.CurrentQuotation is not { } quotation)
        {
            return OrderErrors.NoQuotation(order.OrderNumber);
        }

        var now = StoredTime.Now(clock);
        if (CustomerQuotationRules.CountsAsView(order, quotation, now))
        {
            order.RecordQuotationViewed(now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The order changed meanwhile (an answer, the expiry job, another view): this view isn't counted,
                // and the page shows what is saved now.
                db.ChangeTracker.Clear();
                order = await FindAsync(companyId, orderNumber, cancellationToken) ?? order;
                quotation = order.CurrentQuotation ?? quotation;
            }
        }

        return await ToResponseAsync(order, quotation, now, cancellationToken);
    }

    public Task<Result<CustomerQuotationDetailResponse>> AcceptAsync(
        Guid companyId, string orderNumber, CancellationToken cancellationToken) =>
        AnswerAsync(companyId, orderNumber, QuotationAnswer.Accept, reason: null, cancellationToken);

    public Task<Result<CustomerQuotationDetailResponse>> DeclineAsync(
        Guid companyId, string orderNumber, DeclineQuotationRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(companyId, orderNumber, QuotationAnswer.Decline, request.Reason!.Trim(), cancellationToken);

    /// <summary>
    /// Applies the answer, or explains why it can't be (expired, other answer given). The same answer again returns
    /// the quotation unchanged. A lost race is retried once on freshly loaded data.
    /// </summary>
    private async Task<Result<CustomerQuotationDetailResponse>> AnswerAsync(
        Guid companyId, string orderNumber, QuotationAnswer answer, string? reason, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var order = await FindAsync(companyId, orderNumber, cancellationToken);
            if (order is null)
            {
                return OrderErrors.NotFound(orderNumber);
            }

            if (order.CurrentQuotation is not { } quotation)
            {
                return OrderErrors.NoQuotation(order.OrderNumber);
            }

            var now = StoredTime.Now(clock);
            switch (CustomerQuotationRules.Decide(order, quotation, answer, now))
            {
                case AnswerOutcome.Unchanged:
                    return await ToResponseAsync(order, quotation, now, cancellationToken);
                case AnswerOutcome.Answered:
                    return OrderErrors.QuotationAnswered(order.OrderNumber, ApiValues.Kebab(quotation.Status));
                case AnswerOutcome.Expired:
                    return OrderErrors.QuotationExpired(order.OrderNumber);
                case AnswerOutcome.NotOpen:
                    return OrderErrors.InvalidTransition(
                        order.OrderNumber,
                        ApiValues.Kebab(order.Status),
                        answer == QuotationAnswer.Accept ? "accepted" : "declined");
            }

            if (answer == QuotationAnswer.Accept)
            {
                order.AcceptQuotation(now);
            }
            else
            {
                order.DeclineQuotation(reason!, now);
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return await ToResponseAsync(order, quotation, now, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt == 1)
            {
                // Someone else saved this order first: decide again on what is saved now.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                return OrderErrors.ConcurrentChange(order.OrderNumber);
            }
        }
    }

    /// <summary>One order of the caller's company, tracked, with its quotations. Another company's is not found.</summary>
    private Task<TransportOrder?> FindAsync(Guid companyId, string orderNumber, CancellationToken cancellationToken)
    {
        var number = orderNumber.Trim().ToUpperInvariant();
        return db.Orders
            .AsSplitQuery()
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(o => o.CustomerCompanyId == companyId && o.OrderNumber == number, cancellationToken);
    }

    private async Task<CustomerQuotationDetailResponse> ToResponseAsync(
        TransportOrder order, FareQuotation quotation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sender = (await staff.FindUsersAsync([quotation.PreparedByUserId], cancellationToken)).FirstOrDefault();
        return ToResponse(order, quotation, now, sender?.FullName);
    }

    internal static CustomerQuotationDetailResponse ToResponse(
        TransportOrder order, FareQuotation quotation, DateTimeOffset now, string? senderName) => new(
        order.OrderNumber,
        quotation.QuotationNumber,
        CustomerQuotationRules.EffectiveStatus(quotation, now),
        quotation.VehicleType,
        [.. quotation.Lines.OrderBy(l => l.SortOrder).Select(l => new QuotationLineResponse(l.Kind, l.Label, l.Detail, l.Amount))],
        quotation.Total,
        quotation.ValidUntil,
        quotation.MessageToCustomer,
        quotation.SentAt,
        senderName is null ? null : new QuotationSenderResponse(senderName, SenderRole),
        quotation.RespondedAt,
        quotation.DeclineReason,
        order.Status,
        order.PaymentStatus,
        new QuotedOrderResponse(
            order.Pickup.ToResponse(),
            order.PickupAt,
            order.Destination.ToResponse(),
            order.DeliverBy,
            CustomerOrderDetailService.ToResponse(order.Cargo)));
}
