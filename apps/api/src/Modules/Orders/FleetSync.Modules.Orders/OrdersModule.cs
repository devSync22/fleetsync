using FleetSync.Application.Security;
using FleetSync.Modules.Orders.Application;
using FleetSync.Modules.Orders.Application.Abstractions;
using FleetSync.Modules.Orders.Application.CustomerDashboard;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Application.CustomerQuotations;
using FleetSync.Modules.Orders.Application.Details;
using FleetSync.Modules.Orders.Application.ForChat;
using FleetSync.Modules.Orders.Application.ForPayments;
using FleetSync.Modules.Orders.Application.ForReports;
using FleetSync.Modules.Orders.Application.ForTrips;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Application.Listing;
using FleetSync.Modules.Orders.Application.Quotations;
using FleetSync.Modules.Orders.Endpoints;
using FleetSync.Modules.Orders.Infrastructure.Email;
using FleetSync.Modules.Orders.Infrastructure.Expiry;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Infrastructure.Seeding;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Orders;

/// <summary>
/// The Orders module's public surface. The host calls exactly two methods:
/// <see cref="AddOrdersModule"/> while building services and
/// <see cref="MapOrdersEndpoints"/> after building the app. Everything else is internal.
/// </summary>
public static class OrdersModule
{
    /// <summary>Route prefix for the coordinator's order endpoints.</summary>
    public const string RoutePrefix = "/api/orders";

    /// <summary>Route prefix for the customer's own order endpoints (place, My orders, details).</summary>
    public const string CustomerRoutePrefix = "/api/customer/orders";

    /// <summary>Route prefix for the customer's Quotations list.</summary>
    public const string CustomerQuotationsRoutePrefix = "/api/customer/quotations";

    /// <summary>Route prefix for the customer's Dashboard.</summary>
    public const string CustomerDashboardRoutePrefix = "/api/customer/dashboard";

    /// <summary>Registers the module: database, validators, services and the development seed data.</summary>
    public static IServiceCollection AddOrdersModule(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<OrdersOptions>().Bind(configuration.GetSection(OrdersOptions.SectionName));

        // The interceptor publishes OrderStatusChanged after commit (Orders.Contracts, DI-45).
        services.AddScoped<OrderEventPublisher>();
        services.AddScoped<OrderStatusInterceptor>();
        services.AddDbContext<OrdersDbContext>((provider, options) =>
        {
            OrdersDbContextOptions.Configure(options, connectionString);
            options.AddInterceptors(provider.GetRequiredService<OrderStatusInterceptor>());
        });

        // Readiness probe: /health/ready reports unhealthy if the orders tables can't be reached.
        services.AddHealthChecks()
            .AddDbContextCheck<OrdersDbContext>("orders-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(OrdersModule).Assembly, includeInternalTypes: true);

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<IOrderNumbers, OrderNumbers>();
        services.AddSingleton<FareCalculator>();

        // Infrastructure adapters (swap for production implementations later).
        services.AddSingleton<IOrderEmailSender, PickupFolderOrderEmailSender>();

        // Use-case services, one per screen or flow.
        services.AddScoped<OrderListService>();
        services.AddScoped<OrderDetailService>();
        services.AddScoped<QuotationService>();

        // Customer side: the signed-in customer's company (through Auth.Contracts) and their order screens.
        services.AddScoped<CustomerScope>();
        services.AddScoped<PlaceOrderService>();
        services.AddScoped<CustomerOrderListService>();
        services.AddScoped<CustomerOrderDetailService>();
        services.AddScoped<CustomerQuotationService>();
        services.AddScoped<CustomerQuotationListService>();
        services.AddScoped<CustomerDashboardService>();

        // Expires sent quotations past their validity (DI-46); Orders:QuotationExpiry configures it.
        services.AddScoped<QuotationExpiryRunner>();
        services.AddHostedService<QuotationExpiryService>();

        // The public contract for the Trips module (Orders.Contracts).
        services.AddScoped<IOrdersForTrips, OrdersForTrips>();
        // Read-only facts for the Reports module (Orders.Contracts).
        services.AddScoped<IOrdersForReports, OrdersForReports>();
        // Who is on an order, for the Chat module's rooms (Orders.Contracts, DI-45).
        services.AddScoped<IOrdersForChat, OrdersForChat>();
        // Payable amount and recording card payments, for the Payments module (Orders.Contracts, KAN-393).
        services.AddScoped<IOrdersForPayments, OrdersForPayments>();

        services.AddHostedService<DevOrdersSeeder>();

        return services;
    }

    /// <summary>
    /// Maps every coordinator order endpoint under <see cref="RoutePrefix"/> (Operational Coordinators,
    /// <see cref="FleetSyncPolicies.RequireOperations"/>) and the customer's own under <see cref="CustomerRoutePrefix"/>
    /// (<see cref="FleetSyncPolicies.RequireCustomer"/>).
    /// </summary>
    public static IEndpointRouteBuilder MapOrdersEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Orders")
            .RequireAuthorization(FleetSyncPolicies.RequireOperations);

        group.MapOrderEndpoints();
        group.MapQuotationEndpoints();

        // The customer's own orders: a separate group and policy, so the coordinator group stays unchanged.
        var customer = endpoints.MapGroup(CustomerRoutePrefix)
            .WithTags("Customer orders")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer);

        customer.MapCustomerOrderEndpoints();
        customer.MapCustomerOrderQuotationEndpoints();

        endpoints.MapGroup(CustomerQuotationsRoutePrefix)
            .WithTags("Customer orders")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer)
            .MapCustomerQuotationListEndpoints();

        endpoints.MapGroup(CustomerDashboardRoutePrefix)
            .WithTags("Customer orders")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer)
            .MapCustomerDashboardEndpoints();

        return endpoints;
    }
}
