using System.Net;
using System.Text.RegularExpressions;

namespace FleetSync.Modules.Email.Application.Sending;

internal sealed record RenderedEmailTemplate(string Subject, string? TextBody, string? HtmlBody);

internal interface IEmailTemplateRenderer
{
    bool IsRegistered(string templateKey);

    bool TryRender(string templateKey, IReadOnlyDictionary<string, string>? variables, out RenderedEmailTemplate rendered);
}

/// <summary>
/// Built-in transactional email templates (docs/design/email-module-plan.md §1, §5.1).
/// Substitutes <c>{{key}}</c> placeholders using plain values for text/subject and HTML-encoded values for HTML.
/// </summary>
internal sealed partial class InMemoryEmailTemplateRenderer : IEmailTemplateRenderer
{
    private static readonly IReadOnlyDictionary<string, EmailTemplateDefinition> Templates =
        new Dictionary<string, EmailTemplateDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["email.test"] = new(
                "FleetSync email delivery test",
                "This is a diagnostic test email from FleetSync.\n\n{{message}}",
                "<p>This is a diagnostic test email from <strong>FleetSync</strong>.</p><p>{{message}}</p>"),
            ["auth.verify-email"] = new(
                "Verify your FleetSync email",
                "Hello {{name}},\n\nVerify your email address using this link:\n{{actionUrl}}",
                "<p>Hello {{name}},</p><p>Verify your email address using <a href=\"{{actionUrl}}\">this link</a>.</p>"),
            ["auth.password-reset"] = new(
                "Reset your FleetSync password",
                "Hello {{name}},\n\nReset your password using this link:\n{{actionUrl}}",
                "<p>Hello {{name}},</p><p>Reset your password using <a href=\"{{actionUrl}}\">this link</a>.</p>"),
            ["auth.staff-activation"] = new(
                "Activate your FleetSync staff account",
                "Hello {{name}},\n\nActivate your account using this link:\n{{actionUrl}}",
                "<p>Hello {{name}},</p><p>Activate your account using <a href=\"{{actionUrl}}\">this link</a>.</p>"),
            ["auth.application-received"] = new(
                "FleetSync application received ({{reference}})",
                "Hello {{name}},\n\nYour FleetSync application {{reference}} has been received.",
                "<p>Hello {{name}},</p><p>Your FleetSync application <strong>{{reference}}</strong> has been received.</p>"),
            ["auth.application-approved"] = new(
                "Your FleetSync application was approved",
                "Hello {{name}},\n\nYour FleetSync application {{reference}} has been approved.",
                "<p>Hello {{name}},</p><p>Your FleetSync application <strong>{{reference}}</strong> has been approved.</p>"),
            ["auth.application-rejected"] = new(
                "Update on your FleetSync application",
                "Hello {{name}},\n\nYour FleetSync application {{reference}} was not approved. Reason: {{reason}}",
                "<p>Hello {{name}},</p><p>Your FleetSync application <strong>{{reference}}</strong> was not approved.</p><p>Reason: {{reason}}</p>"),
            ["orders.fare-quotation"] = new(
                "Fare quotation {{quotationNumber}} for order {{orderNumber}}",
                "Hello {{customerName}},\n\nYour fare quotation {{quotationNumber}} for order {{orderNumber}} is {{total}}. Valid until {{validUntil}}.",
                "<p>Hello {{customerName}},</p><p>Your fare quotation <strong>{{quotationNumber}}</strong> for order <strong>{{orderNumber}}</strong> is <strong>{{total}}</strong> (valid until {{validUntil}}).</p>"),
            ["trips.assigned"] = new(
                "Trip assigned: {{tripNumber}}",
                "Trip {{tripNumber}} for order {{orderNumber}} has been assigned.",
                "<p>Trip <strong>{{tripNumber}}</strong> for order <strong>{{orderNumber}}</strong> has been assigned.</p>"),
            ["trips.cancelled"] = new(
                "Trip cancelled: {{tripNumber}}",
                "Trip {{tripNumber}} for order {{orderNumber}} was cancelled. Reason: {{reason}}",
                "<p>Trip <strong>{{tripNumber}}</strong> for order <strong>{{orderNumber}}</strong> was cancelled.</p><p>Reason: {{reason}}</p>"),
            ["trips.completed"] = new(
                "Trip completed: {{tripNumber}}",
                "Trip {{tripNumber}} for order {{orderNumber}} has been completed.",
                "<p>Trip <strong>{{tripNumber}}</strong> for order <strong>{{orderNumber}}</strong> has been completed.</p>"),
            ["maintenance.service-due"] = new(
                "Upcoming vehicle service alert: {{plate}}",
                "Vehicle {{plate}} is due for service ({{serviceType}}) on {{dueDate}}.",
                "<p>Vehicle <strong>{{plate}}</strong> is due for service (<strong>{{serviceType}}</strong>) on {{dueDate}}.</p>"),
            ["maintenance.service-overdue"] = new(
                "Overdue vehicle service alert: {{plate}}",
                "Vehicle {{plate}} has an overdue service ({{serviceType}}) from {{dueDate}}.",
                "<p>Vehicle <strong>{{plate}}</strong> has an overdue service (<strong>{{serviceType}}</strong>) from {{dueDate}}.</p>"),
        };

    public bool IsRegistered(string templateKey) =>
        !string.IsNullOrWhiteSpace(templateKey) && Templates.ContainsKey(templateKey.Trim());

    public bool TryRender(string templateKey, IReadOnlyDictionary<string, string>? variables, out RenderedEmailTemplate rendered)
    {
        if (string.IsNullOrWhiteSpace(templateKey) || !Templates.TryGetValue(templateKey.Trim(), out var template))
        {
            rendered = default!;
            return false;
        }

        rendered = new RenderedEmailTemplate(
            ReplacePlaceholders(template.Subject, variables, htmlEncode: false),
            ReplacePlaceholders(template.TextBody, variables, htmlEncode: false),
            ReplacePlaceholders(template.HtmlBody, variables, htmlEncode: true));
        return true;
    }

    private static string ReplacePlaceholders(string template, IReadOnlyDictionary<string, string>? variables, bool htmlEncode)
    {
        return PlaceholderPattern().Replace(template, match =>
        {
            var key = match.Groups[1].Value;
            if (variables is null || !variables.TryGetValue(key, out var value))
            {
                return string.Empty;
            }

            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_.-]+)\}\}")]
    private static partial Regex PlaceholderPattern();

    private sealed record EmailTemplateDefinition(string Subject, string TextBody, string HtmlBody);
}
