using System.Security.Claims;
using FleetSync.Modules.Payments.Application.Checkout;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Application.CustomerPayments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Payments.Endpoints;

/// <summary>
/// The customer's payment endpoints (plan §4.1, §4.3, §4.4). Every handler resolves the signed-in customer first
/// (<see cref="CustomerScope"/>) and scopes to their company.
/// </summary>
internal static class CustomerPaymentEndpoints
{
    /// <summary>Under <c>/api/customer/orders</c>: start checkout for one order.</summary>
    public static void MapCheckoutEndpoint(this RouteGroupBuilder group)
    {
        group.MapPost("/{orderNumber}/payments", StartAsync)
            .WithName("StartCheckout")
            .WithSummary("Start a PayHere card payment for an order with an accepted quotation; returns the signed payload (201), or the open attempt again (200)")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Under <c>/api/customer/payments</c>: the result page and Payment history.</summary>
    public static void MapCustomerPaymentEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync)
            .WithName("ListCustomerPayments")
            .WithSummary("Payment history: the company's paid, failed and refunded payments, newest first, with the KPI cards")
            .WithValidation<PaymentHistoryQuery>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{paymentNumber}", GetAsync)
            .WithName("GetCustomerPayment")
            .WithSummary("One payment attempt's status, for the result page to poll until it is no longer pending")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Created<CheckoutResponse>, Ok<CheckoutResponse>, ProblemHttpResult>> StartAsync(
        string orderNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CheckoutService checkout,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await checkout.StartAsync(customer.Value, orderNumber, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        var response = result.Value.Response;
        return result.Value.Created
            ? TypedResults.Created($"{PaymentsModule.CustomerPaymentsRoutePrefix}/{response.PaymentNumber}", response)
            : TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<PaymentStatusResponse>, ProblemHttpResult>> GetAsync(
        string paymentNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerPaymentService payments,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await payments.GetAsync(customer.Value, paymentNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<PaymentHistoryResponse>, ProblemHttpResult>> ListAsync(
        [AsParameters] PaymentHistoryQuery query,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerPaymentService payments,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        return TypedResults.Ok(await payments.ListAsync(customer.Value, query, cancellationToken));
    }
}
