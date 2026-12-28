using FleetSync.Modules.Payments.Infrastructure.PayHere;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>
/// The "Payments:PayHere" settings: binding, the startup check per environment (missing settings disable Payments with a
/// warning; given settings are validated strictly), and keeping the secret out of text.
/// </summary>
public class PayHereOptionsTests
{
    private const string Secret = "TestSecret-NotReal-1234567890";

    [Fact]
    public void Binds_the_PayHere_section_and_defaults_to_the_sandbox()
    {
        var options = Resolve(Environments.Development, new()
        {
            ["Payments:PayHere:MerchantId"] = "1211149",
            ["Payments:PayHere:MerchantSecret"] = Secret,
        });

        Assert.Equal("1211149", options.MerchantId);
        Assert.Equal(Secret, options.MerchantSecret);
        Assert.True(options.Sandbox);
        Assert.True(options.IsConfigured);
    }

    [Fact]
    public void Binds_Sandbox_false_for_live_payments()
    {
        var options = Resolve(Environments.Production, new()
        {
            ["Payments:PayHere:MerchantId"] = "1211149",
            ["Payments:PayHere:MerchantSecret"] = Secret,
            ["Payments:PayHere:Sandbox"] = "false",
            ["Payments:PayHere:NotifyUrl"] = "https://api.example.lk/api/payments/payhere/notify",
        });

        Assert.False(options.Sandbox);
    }

    [Fact]
    public void Production_needs_an_https_notify_url()
    {
        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Production, new()
        {
            ["Payments:PayHere:MerchantId"] = "1211149",
            ["Payments:PayHere:MerchantSecret"] = Secret,
            ["Payments:PayHere:NotifyUrl"] = "http://api.example.lk/api/payments/payhere/notify",
        }));

        Assert.Contains("NotifyUrl must be an absolute https URL", error.Message);
    }

    [Fact]
    public void Urls_default_to_the_local_web_and_api()
    {
        var options = Resolve(Environments.Development, []);

        Assert.Equal("http://localhost:5173/customer/payments/{paymentNumber}", options.ReturnUrl);
        Assert.Equal("http://localhost:5173/customer/quotations/{orderNumber}/pay", options.CancelUrl);
        Assert.EndsWith("/api/payments/payhere/notify", options.NotifyUrl);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("Production")]
    public void Without_both_merchant_settings_the_API_starts_with_Payments_disabled(string environment)
    {
        // In Production too, and the default http NotifyUrl doesn't matter while Payments is disabled.
        var options = Resolve(environment, []);

        Assert.False(options.IsConfigured);
    }

    [Theory]
    [InlineData("1211149", null)]
    [InlineData(null, Secret)]
    public void Production_still_refuses_half_of_the_merchant_settings(string? merchantId, string? secret)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Payments:PayHere:NotifyUrl"] = "https://api.example.lk/api/payments/payhere/notify",
        };
        if (merchantId is not null) settings["Payments:PayHere:MerchantId"] = merchantId;
        if (secret is not null) settings["Payments:PayHere:MerchantSecret"] = secret;

        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Production, settings));

        Assert.Contains("or neither", error.Message);
    }

    [Fact]
    public async Task A_disabled_Payments_logs_one_warning_at_startup_naming_the_settings()
    {
        var logger = new CapturingLogger();
        var check = new PayHereStartupCheck(
            Options.Create(new PayHereOptions()), new TestEnvironment(Environments.Production), logger);

        await check.StartAsync(CancellationToken.None);

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("Payments is disabled in Production", message);
        Assert.Contains("Payments__PayHere__MerchantSecret", message);
        Assert.Contains("503 payments.gateway_unavailable", message);
    }

    [Fact]
    public async Task A_configured_Payments_logs_nothing_at_startup()
    {
        var logger = new CapturingLogger();
        var check = new PayHereStartupCheck(
            Options.Create(new PayHereOptions { MerchantId = "1211149", MerchantSecret = Secret }),
            new TestEnvironment(Environments.Production), logger);

        await check.StartAsync(CancellationToken.None);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void The_startup_check_is_registered()
    {
        var services = new ServiceCollection();
        services.AddPaymentsModule(new ConfigurationBuilder().Build(), "Host=127.0.0.1;Database=unused");

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(PayHereStartupCheck));
    }

    [Theory]
    [InlineData("1211149", null)]
    [InlineData(null, Secret)]
    public void Only_one_of_id_and_secret_is_refused(string? merchantId, string? secret)
    {
        var settings = new Dictionary<string, string?>();
        if (merchantId is not null) settings["Payments:PayHere:MerchantId"] = merchantId;
        if (secret is not null) settings["Payments:PayHere:MerchantSecret"] = secret;

        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Development, settings));

        Assert.Contains("or neither", error.Message);
    }

    [Fact]
    public void A_merchant_id_must_be_digits()
    {
        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Development, new()
        {
            ["Payments:PayHere:MerchantId"] = "merchant-1",
            ["Payments:PayHere:MerchantSecret"] = Secret,
        }));

        Assert.Contains("digits only", error.Message);
    }

    [Fact]
    public void Production_with_settings_still_needs_a_digits_merchant_id()
    {
        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Production, new()
        {
            ["Payments:PayHere:MerchantId"] = "merchant-1",
            ["Payments:PayHere:MerchantSecret"] = Secret,
            ["Payments:PayHere:NotifyUrl"] = "https://api.example.lk/api/payments/payhere/notify",
        }));

        Assert.Contains("digits only", error.Message);
    }

    [Fact]
    public void Validation_messages_never_contain_the_secret()
    {
        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Production, new()
        {
            ["Payments:PayHere:MerchantSecret"] = Secret,
        }));

        Assert.DoesNotContain(Secret, error.Message);
    }

    [Fact]
    public void ToString_hides_the_secret()
    {
        var options = new PayHereOptions { MerchantId = "1211149", MerchantSecret = Secret };

        Assert.DoesNotContain(Secret, options.ToString());
        Assert.Contains("MerchantSecret=<set>", options.ToString());
    }

    private static PayHereOptions Resolve(string environment, Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(environment));
        services.AddPaymentsModule(configuration, "Host=127.0.0.1;Database=unused");

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<PayHereOptions>>().Value;
    }

    private sealed class CapturingLogger : ILogger<PayHereStartupCheck>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "FleetSync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
