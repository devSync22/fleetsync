using System.Security.Claims;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Application.Invoices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Payments.Endpoints;

/// <summary>The customer's invoices (payments-module-plan.md, "As built (invoices)"), under <c>/api/customer/invoices</c>.</summary>
internal static class CustomerInvoiceEndpoints
{
    public static void MapCustomerInvoiceEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/{invoiceNumber}/pdf", GetPdfAsync)
            .WithName("GetCustomerInvoicePdf")
            .WithSummary("Download a paid order's invoice as a PDF (Invoice_INV-yyyy-nnnnnn.pdf); another company's invoice is 404")
            .Produces(StatusCodes.Status200OK, contentType: InvoicePdfContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private const string InvoicePdfContentType = Infrastructure.Invoices.InvoicePdf.ContentType;

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetPdfAsync(
        string invoiceNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerInvoiceService invoices,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await invoices.GetPdfAsync(customer.Value, invoiceNumber, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        var file = result.Value;
        return TypedResults.File(file.Content, file.ContentType, file.FileName);
    }
}
