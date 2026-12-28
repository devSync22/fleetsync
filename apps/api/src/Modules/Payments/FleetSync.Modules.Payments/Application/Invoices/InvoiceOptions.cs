namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>
/// Settings from "Payments:Invoice": the company details printed in the invoice header, and the startup backfill.
/// Nothing is hard-coded: a detail left empty is simply not printed.
/// </summary>
internal sealed class InvoiceOptions
{
    public const string SectionName = "Payments:Invoice";

    public string? CompanyName { get; set; }

    public string? CompanyAddress { get; set; }

    public string? CompanyPhone { get; set; }

    public string? CompanyEmail { get; set; }

    /// <summary>
    /// At startup, issue the invoices missing for payments that already succeeded (<see cref="InvoiceBackfill"/>).
    /// Safe to run any number of times: a payment that has an invoice is skipped.
    /// </summary>
    public bool BackfillOnStartup { get; set; } = true;
}
