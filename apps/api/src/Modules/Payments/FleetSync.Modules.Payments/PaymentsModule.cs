using System.Threading.RateLimiting;
using FleetSync.Application.Security;
using FleetSync.Modules.Payments.Application;
using FleetSync.Modules.Payments.Application.Checkout;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Application.CustomerPayments;
using FleetSync.Modules.Payments.Application.Invoices;
using FleetSync.Modules.Payments.Application.Notify;
using FleetSync.Modules.Payments.Contracts;
using FleetSync.Modules.Payments.Endpoints;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments;

/// <summary>
/// The Payments module's public surface (payments-module-plan.md). The host calls <see cref="AddPaymentsModule"/>
/// and <see cref="MapPaymentsEndpoints"/>. Needs the Orders module (IOrdersForPayments) and the Auth module
/// (ICustomerDirectory) for their contracts.
/// </summary>
public static class PaymentsModule
{
    /// <summary>The customer's payments: status (result page) and history.</summary>
    public const string CustomerPaymentsRoutePrefix = "/api/customer/payments";

    /// <summary>Start checkout sits under the order: <c>POST /api/customer/orders/{orderNumber}/payments</c>.</summary>
    public const string CustomerOrdersRoutePrefix = "/api/customer/orders";

    /// <summary>The customer's invoices: <c>GET /api/customer/invoices/{invoiceNumber}/pdf</c>.</summary>
    public const string CustomerInvoicesRoutePrefix = "/api/customer/invoices";

    /// <summary>Where PayHere posts results.</summary>
    public const string NotifyRoute = "/api/payments/payhere/notify";

    /// <summary>Rate-limit policy for the notify endpoint (its own, separate from the auth limiter; plan §7.5).</summary>
    public const string NotifyRateLimit = "payments-notify";

    /// <summary>
    /// Registers the module: database, PayHere settings (checked at startup when given; when absent Payments is disabled
    /// and a warning is logged), checkout, notify, history and invoices (issued on success, missing ones backfilled at startup).
    /// </summary>
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<PayHereOptions>()
            .Bind(configuration.GetSection(PayHereOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PayHereOptions>, PayHereOptionsValidator>();
        // Missing merchant settings disable Payments instead of stopping the host; this logs it once.
        services.AddHostedService<PayHereStartupCheck>();
        services.AddOptions<PaymentsOptions>()
            .Bind(configuration.GetSection(PaymentsOptions.SectionName))
            .Validate(o => o.PendingTimeoutMinutes >= 1 && o.NotifyPermitLimit >= 1, "Payments settings are out of range.")
            .ValidateOnStart();

        services.AddDbContext<PaymentsDbContext>(options => PaymentsDbContextOptions.Configure(options, connectionString));

        // Readiness probe: /health/ready reports unhealthy if the payments tables can't be reached.
        services.AddHealthChecks()
            .AddDbContextCheck<PaymentsDbContext>("payments-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(PaymentsModule).Assembly, includeInternalTypes: true);
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<CustomerScope>();
        services.AddScoped<IPaymentNumbers, PaymentNumbers>();
        services.AddScoped<PaymentTransactions>();
        services.AddScoped<PaymentEventPublisher>();
        services.AddScoped<CheckoutService>();
        services.AddScoped<NotifyService>();
        services.AddScoped<CustomerPaymentService>();

        // Invoices: issued after a successful notify, backfilled at startup, downloaded as PDF; Orders reads the numbers.
        services.AddOptions<InvoiceOptions>().Bind(configuration.GetSection(InvoiceOptions.SectionName));
        services.AddScoped<IInvoiceNumbers, InvoiceNumbers>();
        services.AddScoped<InvoiceIssuer>();
        services.AddScoped<IPaymentEventHandler<PaymentSucceeded>, InvoiceOnPaymentSucceeded>();
        services.AddScoped<CustomerInvoiceService>();
        services.AddScoped<IInvoiceLookup, InvoiceLookup>();
        services.AddHostedService<InvoiceBackfill>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(NotifyRateLimit, context =>
            {
                var permits = context.RequestServices.GetRequiredService<IOptions<PaymentsOptions>>().Value.NotifyPermitLimit;
                var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permits,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    /// <summary>
    /// Maps checkout (under the customer's orders), payment status and history and the invoice PDF
    /// (<see cref="FleetSyncPolicies.RequireCustomer"/>), and the anonymous PayHere notify.
    /// </summary>
    public static IEndpointRouteBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(CustomerOrdersRoutePrefix)
            .WithTags("Customer payments")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer)
            .MapCheckoutEndpoint();

        endpoints.MapGroup(CustomerPaymentsRoutePrefix)
            .WithTags("Customer payments")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer)
            .MapCustomerPaymentEndpoints();

        endpoints.MapGroup(CustomerInvoicesRoutePrefix)
            .WithTags("Customer payments")
            .RequireAuthorization(FleetSyncPolicies.RequireCustomer)
            .MapCustomerInvoiceEndpoints();

        endpoints.MapPayHereNotifyEndpoint();
        return endpoints;
    }
}
