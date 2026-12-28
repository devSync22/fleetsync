using FleetSync.Application.Security;
using FleetSync.Modules.Email.Application.Logs;
using FleetSync.Modules.Email.Application.Sending;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Endpoints;
using FleetSync.Modules.Email.Infrastructure.Delivery;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using FleetSync.Modules.Email.Infrastructure.Storage;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email;

/// <summary>
/// The Email module's public surface (ADR-0002, docs/design/email-module-plan.md). The host calls
/// <see cref="AddEmailModule"/> and <see cref="MapEmailEndpoints"/>; everything else is internal.
/// Other modules send transactional email through <c>FleetSync.Modules.Email.Contracts</c>.
/// </summary>
public static class EmailModule
{
    public const string RoutePrefix = "/api/emails";

    public static IServiceCollection AddEmailModule(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();

        services.AddDbContext<EmailDbContext>(options => EmailDbContextOptions.Configure(options, connectionString));

        services.AddHealthChecks()
            .AddDbContextCheck<EmailDbContext>("email-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(EmailModule).Assembly, includeInternalTypes: true);

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IAttachmentStorage, FileSystemAttachmentStorage>();
        services.AddSingleton<IEmailTemplateRenderer, InMemoryEmailTemplateRenderer>();
        services.AddSingleton<EmailDispatchSignal>();
        services.AddSingleton<MimeMessageFactory>();
        services.AddSingleton<PickupEmailTransport>();
        services.AddSingleton<MailKitSmtpTransport>();
        services.AddSingleton<IEmailTransport>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<EmailOptions>>().Value;
            return options.Transport.Trim().ToLowerInvariant() switch
            {
                "pickup" => sp.GetRequiredService<PickupEmailTransport>(),
                "smtp" => sp.GetRequiredService<MailKitSmtpTransport>(),
                var unknown => throw new InvalidOperationException(
                    $"Unsupported Email:Transport '{unknown}'. Expected 'Pickup' or 'Smtp'."),
            };
        });

        services.AddScoped<EmailService>();
        services.AddScoped<IEmailService>(sp => sp.GetRequiredService<EmailService>());
        services.AddScoped<EmailLogService>();

        services.AddHostedService<EmailDispatchWorker>();

        return services;
    }

    public static IEndpointRouteBuilder MapEmailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Email")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        group.MapEmailRoutes();

        return endpoints;
    }
}
