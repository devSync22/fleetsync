using FleetSync.Modules.Chat.Application;

namespace FleetSync.Modules.Chat.UnitTests;

public sealed class NotificationPreviewTests
{
    [Fact]
    public void Short_text_is_kept_as_it_is() => Assert.Equal("On my way", ChatService.Preview("On my way"));

    [Fact]
    public void Long_text_is_cut_to_100_characters_with_an_ellipsis()
    {
        var preview = ChatService.Preview(new string('a', 250));

        Assert.Equal(100, preview.Length);
        Assert.EndsWith("…", preview);
    }

    [Fact]
    public void An_emoji_on_the_cut_is_never_split()
    {
        // 98 letters, then an emoji (two UTF-16 chars) across the 99th/100th position.
        var preview = ChatService.Preview(new string('a', 98) + "🚚" + new string('b', 50));

        Assert.Equal(new string('a', 98) + "…", preview);
    }
}
