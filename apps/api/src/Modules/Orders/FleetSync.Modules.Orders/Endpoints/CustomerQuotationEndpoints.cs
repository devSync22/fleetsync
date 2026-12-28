using System.Security.Claims;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Application.CustomerQuotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Orders.Endpoints;

/// <summary>
/// The customer's Fare quotation page (view, accept, decline) and Quotations list. Like the other customer endpoints,
/// every handler resolves the signed-in customer first (<see cref="CustomerScope"/>) and scopes to their company.
/// </summary>
internal static class CustomerQuotationEndpoints
{
    /// <summary>Under <see cref="OrdersModule.CustomerRoutePrefix"/>: one order's quotation and the answers to it.</summary>
    public static void MapCustomerOrderQuotationEndpoints(this RouteGroupBuilder group)
    {
        var quotation = group.MapGroup("/{orderNumber}/quotation");

        quotation.MapGet("/", GetAsync)
            .WithName("GetCustomerQuotation")
            .WithSummary("The order's current quotation; opening it counts as a view while it can still be answered")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        quotation.MapPost("/accept", AcceptAsync)
            .WithName("AcceptCustomerQuotation")
            .WithSummary("Accept a quotation that is still valid: the order becomes accepted and waits for payment")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        quotation.MapPost("/decline", DeclineAsync)
            .WithName("DeclineCustomerQuotation")
            .WithSummary("Decline a quotation that is still valid, with a reason for the coordinator; the order closes")
            .WithValidation<DeclineQuotationRequest>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>Under <see cref="OrdersModule.CustomerQuotationsRoutePrefix"/>: the Quotations list.</summary>
    public static void MapCustomerQuotationListEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync)
            .WithName("ListCustomerQuotations")
            .WithSummary("Quotations: the company's current quotations in one tab, with tab counts and the soonest to expire")
            .WithValidation<CustomerQuotationListQuery>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<Results<Ok<CustomerQuotationDetailResponse>, ProblemHttpResult>> GetAsync(
        string orderNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerQuotationService quotations,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await quotations.GetAsync(customer.Value.CompanyId, orderNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<CustomerQuotationDetailResponse>, ProblemHttpResult>> AcceptAsync(
        string orderNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerQuotationService quotations,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await quotations.AcceptAsync(customer.Value.CompanyId, orderNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<CustomerQuotationDetailResponse>, ProblemHttpResult>> DeclineAsync(
        string orderNumber,
        DeclineQuotationRequest request,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerQuotationService quotations,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await quotations.DeclineAsync(customer.Value.CompanyId, orderNumber, request, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<CustomerQuotationListResponse>, ProblemHttpResult>> ListAsync(
        [AsParameters] CustomerQuotationListQuery query,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerQuotationListService quotations,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        return customer.IsSuccess
            ? TypedResults.Ok(await quotations.ListAsync(customer.Value.CompanyId, query, cancellationToken))
            : customer.Error.ToProblem();
    }
}
