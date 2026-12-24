namespace FleetSync.Modules.Payments.Contracts;

/// <summary>
/// Read access to issued invoices for other modules (payments-module-plan.md, "As built (invoices)"). Orders uses it to
/// show the invoice number next to a payment on the customer dashboard. Implemented by the Payments module.
/// </summary>
public interface IInvoiceLookup
{
    /// <summary>
    /// The invoice number ("INV-2026-000001") of each order that has one, keyed by order id. Only the given company's
    /// invoices are returned; orders without an invoice are left out.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> FindNumbersByOrderAsync(
        Guid customerCompanyId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default);
}
