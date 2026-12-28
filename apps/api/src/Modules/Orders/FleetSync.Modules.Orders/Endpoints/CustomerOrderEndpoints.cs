using System.Security.Claims;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Orders.Endpoints;

/// <summary>
/// The customer's order screens: New order, My orders and Order details. Every handler resolves the signed-in
/// customer first (<see cref="CustomerScope"/>) and scopes everything to their company.
/// </summary>
internal static class CustomerOrderEndpoints
{
    public static void MapCustomerOrderEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/", PlaceAsync)
            .WithName("PlaceCustomerOrder")
            .WithSummary("Place a transport order for the signed-in customer's company (starts as pending review)")
            .WithValidation<PlaceOrderRequest>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/", ListAsync)
            .WithName("ListCustomerOrders")
            .WithSummary("My orders: the company's orders in one tab, filtered by search and period, newest first, with tab counts")
            .WithValidation<CustomerOrderListQuery>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{orderNumber}", GetAsync)
            .WithName("GetCustomerOrder")
            .WithSummary("One of the company's orders with its route, cargo, current quotation and history")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Created<PlacedOrderResponse>, ProblemHttpResult>> PlaceAsync(
        PlaceOrderRequest request,
        ClaimsPrincipal user,
        CustomerScope scope,
        PlaceOrderService orders,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await orders.PlaceAsync(customer.Value, request, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{OrdersModule.CustomerRoutePrefix}/{result.Value.OrderNumber}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<CustomerOrderListResponse>, ProblemHttpResult>> ListAsync(
        [AsParameters] CustomerOrderListQuery query,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerOrderListService orders,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        return customer.IsSuccess
            ? TypedResults.Ok(await orders.ListAsync(customer.Value.CompanyId, query, cancellationToken))
            : customer.Error.ToProblem();
    }

    private static async Task<Results<Ok<CustomerOrderDetailResponse>, ProblemHttpResult>> GetAsync(
        string orderNumber,
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerOrderDetailService orders,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        if (!customer.IsSuccess)
        {
            return customer.Error.ToProblem();
        }

        var result = await orders.GetAsync(customer.Value.CompanyId, orderNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
