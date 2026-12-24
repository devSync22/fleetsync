using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// The "Email" settings and <see cref="EmailOptionsValidator"/> (ValidateOnStart): a bad value stops the host with a
/// clear message, and the shipped appsettings.json must start in Production without any Email secrets (KAN-357 review).
/// </summary>
public class EmailOptionsTests
{
    private static readonly EmailOptionsValidator Validator = new();

    [Fact]
    public void The_built_in_defaults_are_valid()
    {
        Assert.True(Validator.Validate(null, new EmailOptions()).Succeeded);
    }

    [Fact]
    public void The_shipped_appsettings_json_starts_in_Production_without_email_secrets()
    {
        // Production reads only appsettings.json (+ environment variables); Development and user secrets don't apply.
        var options = Bind(new ConfigurationBuilder().AddJsonFile(AppSettingsPath(), optional: false));

        Assert.Equal("Pickup", options.Transport, ignoreCase: true);
        var result = Validator.Validate(null, options);
        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Fact]
    public void Choosing_smtp_in_Production_without_a_host_is_refused_with_a_clear_message()
    {
        var options = Bind(new ConfigurationBuilder()
            .AddJsonFile(AppSettingsPath(), optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:Transport"] = "smtp" }));

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Email:Smtp:Host must be set when Email:Transport is 'Smtp'.", result.Failures!);
    }

    [Theory]
    [InlineData("smtp")]
    [InlineData("SMTP")]
    [InlineData(" Smtp ")]
    public void Smtp_with_a_host_is_valid_whatever_the_case(string transport)
    {
        var options = new EmailOptions { Transport = transport };
        options.Smtp.Host = "smtp.example.lk";

        Assert.True(Validator.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("sendgrid")]
    [InlineData("")]
    public void An_unknown_transport_is_refused(string transport)
    {
        var result = Validator.Validate(null, new EmailOptions { Transport = transport });

        Assert.Contains("Email:Transport must be 'Pickup' or 'Smtp'.", result.Failures!);
    }

    [Fact]
    public void Pickup_needs_a_pickup_directory()
    {
        var result = Validator.Validate(null, new EmailOptions { PickupDirectory = " " });

        Assert.Contains("Email:PickupDirectory must not be blank when Email:Transport is 'Pickup'.", result.Failures!);
    }

    [Fact]
    public void The_attachment_spool_path_is_required()
    {
        var result = Validator.Validate(null, new EmailOptions { AttachmentSpoolPath = "" });

        Assert.Contains("Email:AttachmentSpoolPath must not be blank.", result.Failures!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not an address")]
    public void The_from_address_must_be_a_valid_address(string from)
    {
        var result = Validator.Validate(null, new EmailOptions { FromAddress = from });

        Assert.Contains("Email:FromAddress must be a valid email address.", result.Failures!);
    }

    [Fact]
    public void A_reply_to_address_is_optional_but_must_be_valid_when_given()
    {
        Assert.True(Validator.Validate(null, new EmailOptions { ReplyToAddress = null }).Succeeded);
        Assert.True(Validator.Validate(null, new EmailOptions { ReplyToAddress = "ops@fleetsync.lk" }).Succeeded);

        var result = Validator.Validate(null, new EmailOptions { ReplyToAddress = "ops at fleetsync" });
        Assert.Contains("Email:ReplyToAddress must be a valid email address when configured.", result.Failures!);
    }

    [Theory]
    [InlineData(0, "Email:Smtp:Port must be between 1 and 65535.")]
    [InlineData(65536, "Email:Smtp:Port must be between 1 and 65535.")]
    public void The_smtp_port_must_be_a_real_port(int port, string message)
    {
        var options = new EmailOptions();
        options.Smtp.Port = port;

        Assert.Contains(message, Validator.Validate(null, options).Failures!);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    public void The_smtp_timeout_is_between_1_and_120_seconds(int seconds)
    {
        var options = new EmailOptions();
        options.Smtp.TimeoutSeconds = seconds;

        Assert.Contains("Email:Smtp:TimeoutSeconds must be between 1 and 120.", Validator.Validate(null, options).Failures!);
    }

    [Theory]
    [InlineData("starttls", true)]
    [InlineData("ssl-on-connect", true)]
    [InlineData("SslOnConnect", true)]
    [InlineData("none", true)]
    [InlineData("tls", false)]
    public void Only_known_smtp_security_modes_are_accepted(string mode, bool valid)
    {
        var options = new EmailOptions();
        options.Smtp.SecurityMode = mode;

        Assert.Equal(valid, Validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Retry_settings_must_be_at_least_one()
    {
        var options = new EmailOptions();
        options.Retry.MaxAttempts = 0;
        options.Retry.BaseDelaySeconds = 0;
        options.Retry.PollIntervalSeconds = 0;
        options.Retry.BatchSize = 0;

        var failures = Validator.Validate(null, options).Failures!.ToList();

        Assert.Contains("Email:Retry:MaxAttempts must be at least 1.", failures);
        Assert.Contains("Email:Retry:BaseDelaySeconds must be at least 1.", failures);
        Assert.Contains("Email:Retry:PollIntervalSeconds must be at least 1.", failures);
        Assert.Contains("Email:Retry:BatchSize must be at least 1.", failures);
    }

    [Fact]
    public void The_total_attachment_limit_cannot_be_smaller_than_one_attachment()
    {
        var options = new EmailOptions();
        options.Limits.MaxAttachmentSizeBytes = 2_000;
        options.Limits.MaxTotalAttachmentSizeBytes = 1_000;

        Assert.Contains(
            "Email:Limits:MaxTotalAttachmentSizeBytes must be greater than or equal to MaxAttachmentSizeBytes.",
            Validator.Validate(null, options).Failures!);
    }

    [Fact]
    public void Missing_sections_are_reported_instead_of_crashing()
    {
        var options = new EmailOptions { Smtp = null!, Retry = null!, Limits = null! };

        var failures = Validator.Validate(null, options).Failures!.ToList();

        Assert.Contains("Email:Smtp configuration section is required.", failures);
        Assert.Contains("Email:Retry configuration section is required.", failures);
        Assert.Contains("Email:Limits configuration section is required.", failures);
    }

    private static EmailOptions Bind(IConfigurationBuilder builder)
    {
        var options = new EmailOptions();
        builder.Build().GetSection(EmailOptions.SectionName).Bind(options);
        return options;
    }

    /// <summary>The API's real appsettings.json, found by walking up from the test output folder to apps/api.</summary>
    private static string AppSettingsPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "FleetSync.Api", "appsettings.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("apps/api/src/FleetSync.Api/appsettings.json was not found above the test output.");
    }
}
