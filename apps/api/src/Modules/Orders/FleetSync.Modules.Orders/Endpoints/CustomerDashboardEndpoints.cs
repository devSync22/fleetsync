using System.Security.Claims;
using FleetSync.Modules.Orders.Application.CustomerDashboard;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Orders.Endpoints;

/// <summary>
/// The customer's Dashboard. Like the other customer endpoints, the handler resolves the signed-in customer first
/// (<see cref="CustomerScope"/>) and scopes everything to their company.
/// </summary>
internal static class CustomerDashboardEndpoints
{
    /// <summary>Under <see cref="OrdersModule.CustomerDashboardRoutePrefix"/>.</summary>
    public static void MapCustomerDashboardEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", GetAsync)
            .WithName("GetCustomerDashboard")
            .WithSummary("Dashboard: KPI counts, the soonest awaiting quotation, the newest orders, the trip on the road and the newest payments")
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<Results<Ok<CustomerDashboardResponse>, ProblemHttpResult>> GetAsync(
        ClaimsPrincipal user,
        CustomerScope scope,
        CustomerDashboardService dashboard,
        CancellationToken cancellationToken)
    {
        var customer = await scope.ResolveAsync(user.GetUserId(), cancellationToken);
        return customer.IsSuccess
            ? TypedResults.Ok(await dashboard.GetAsync(customer.Value, cancellationToken))
            : customer.Error.ToProblem();
    }
}
