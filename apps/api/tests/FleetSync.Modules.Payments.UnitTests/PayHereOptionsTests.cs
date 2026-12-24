using FleetSync.Modules.Payments.Infrastructure.PayHere;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>The "Payments:PayHere" settings: binding, the startup check per environment, and keeping the secret out of text.</summary>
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
        });

        Assert.False(options.Sandbox);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Outside_production_both_may_be_empty(string environment)
    {
        var options = Resolve(environment, []);

        Assert.False(options.IsConfigured);
    }

    [Fact]
    public void Production_refuses_to_start_without_the_merchant_settings()
    {
        var error = Assert.Throws<OptionsValidationException>(() => Resolve(Environments.Production, []));

        Assert.Contains("Payments:PayHere:MerchantSecret must be set in Production", error.Message);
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
        services.AddPaymentsModule(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<PayHereOptions>>().Value;
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "FleetSync.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
