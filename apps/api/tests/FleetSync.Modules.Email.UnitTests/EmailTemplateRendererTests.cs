using FleetSync.Modules.Email.Application.Sending;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>The built-in templates: <c>{{key}}</c> placeholders, HTML-encoded only in the HTML body.</summary>
public class EmailTemplateRendererTests
{
    private readonly InMemoryEmailTemplateRenderer _renderer = new();

    [Theory]
    [InlineData("trips.assigned")]
    [InlineData(" TRIPS.ASSIGNED ")]
    public void Template_keys_ignore_case_and_spaces(string key)
    {
        Assert.True(_renderer.IsRegistered(key));
    }

    [Theory]
    [InlineData("trips.unknown")]
    [InlineData("")]
    public void Unknown_keys_are_not_registered_and_do_not_render(string key)
    {
        Assert.False(_renderer.IsRegistered(key));
        Assert.False(_renderer.TryRender(key, null, out _));
    }

    [Fact]
    public void Placeholders_are_filled_in_the_subject_and_both_bodies()
    {
        var ok = _renderer.TryRender(
            "trips.cancelled",
            new Dictionary<string, string> { ["tripNumber"] = "TRP-2208", ["orderNumber"] = "ORD-1053", ["reason"] = "Truck broke down" },
            out var rendered);

        Assert.True(ok);
        Assert.Equal("Trip cancelled: TRP-2208", rendered.Subject);
        Assert.Equal("Trip TRP-2208 for order ORD-1053 was cancelled. Reason: Truck broke down", rendered.TextBody);
        Assert.Contains("<strong>TRP-2208</strong>", rendered.HtmlBody);
        Assert.Contains("Reason: Truck broke down", rendered.HtmlBody);
    }

    [Fact]
    public void Values_are_html_encoded_in_the_html_body_only()
    {
        _renderer.TryRender(
            "trips.cancelled",
            new Dictionary<string, string> { ["tripNumber"] = "TRP-1", ["orderNumber"] = "ORD-1", ["reason"] = "<script>x</script> & more" },
            out var rendered);

        Assert.Contains("&lt;script&gt;x&lt;/script&gt; &amp; more", rendered.HtmlBody);
        Assert.DoesNotContain("<script>", rendered.HtmlBody);
        Assert.EndsWith("<script>x</script> & more", rendered.TextBody);
    }

    [Fact]
    public void Missing_values_become_empty_text()
    {
        _renderer.TryRender("trips.assigned", variables: null, out var rendered);

        Assert.Equal("Trip assigned: ", rendered.Subject);
        Assert.DoesNotContain("{{", rendered.TextBody);
        Assert.DoesNotContain("{{", rendered.HtmlBody);
    }
}
