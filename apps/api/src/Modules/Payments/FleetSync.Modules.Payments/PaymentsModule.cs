using FleetSync.Modules.Payments.Infrastructure.PayHere;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments;

/// <summary>
/// The Payments module's public surface (payments-module-plan.md). The host calls <see cref="AddPaymentsModule"/>.
/// For now it only binds and checks the PayHere settings; the database, checkout and notify endpoints
/// (and a <c>MapPaymentsEndpoints</c>) come in the next slice.
/// </summary>
public static class PaymentsModule
{
    /// <summary>Registers the module: the PayHere settings, checked at startup.</summary>
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PayHereOptions>()
            .Bind(configuration.GetSection(PayHereOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PayHereOptions>, PayHereOptionsValidator>();

        return services;
    }
}
