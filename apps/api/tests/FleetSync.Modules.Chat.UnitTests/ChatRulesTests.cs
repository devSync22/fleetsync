using FleetSync.Modules.Chat.Domain;

namespace FleetSync.Modules.Chat.UnitTests;

public sealed class ChatRulesTests
{
    // Every one of the 16 sender → recipient combinations, so a new rule can't slip in unnoticed (DI-21).
    [Theory]
    [InlineData(ChatRole.Coordinator, ChatRole.Coordinator, false)]
    [InlineData(ChatRole.Coordinator, ChatRole.Customer, true)]
    [InlineData(ChatRole.Coordinator, ChatRole.Driver, true)]
    [InlineData(ChatRole.Coordinator, ChatRole.Mechanic, true)]
    [InlineData(ChatRole.Customer, ChatRole.Coordinator, true)]
    [InlineData(ChatRole.Customer, ChatRole.Customer, false)]
    [InlineData(ChatRole.Customer, ChatRole.Driver, false)]
    [InlineData(ChatRole.Customer, ChatRole.Mechanic, false)]
    [InlineData(ChatRole.Driver, ChatRole.Coordinator, true)]
    [InlineData(ChatRole.Driver, ChatRole.Customer, false)]
    [InlineData(ChatRole.Driver, ChatRole.Driver, false)]
    [InlineData(ChatRole.Driver, ChatRole.Mechanic, true)]
    [InlineData(ChatRole.Mechanic, ChatRole.Coordinator, true)]
    [InlineData(ChatRole.Mechanic, ChatRole.Customer, false)]
    [InlineData(ChatRole.Mechanic, ChatRole.Driver, true)]
    [InlineData(ChatRole.Mechanic, ChatRole.Mechanic, false)]
    internal void CanMessage_follows_the_DI_21_pairs(ChatRole sender, ChatRole recipient, bool allowed) =>
        Assert.Equal(allowed, ChatRules.CanMessage(sender, recipient));

    [Theory]
    [InlineData("pending-review", null, false)]
    [InlineData("quoted", null, false)]
    [InlineData("in-progress", "in-progress", false)]
    [InlineData("completed", null, true)]
    [InlineData("cancelled", null, true)]
    [InlineData("declined", null, true)]
    [InlineData("quotation-expired", null, true)]
    [InlineData("in-progress", "completed", true)]
    [InlineData("trip-scheduled", "cancelled", true)]
    public void IsReadOnly_when_the_order_or_trip_is_closed(string orderStatus, string? tripStatus, bool readOnly) =>
        Assert.Equal(readOnly, ChatRules.IsReadOnly(orderStatus, tripStatus));

    [Fact]
    public void A_conversation_needs_two_different_people()
    {
        var me = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new ChatConversation(Guid.NewGuid(), "ORD-1", me, me, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void The_pair_is_stored_the_same_whichever_side_starts()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var ab = new ChatConversation(Guid.NewGuid(), "ORD-1", a, b, DateTimeOffset.UtcNow);
        var ba = new ChatConversation(Guid.NewGuid(), "ORD-1", b, a, DateTimeOffset.UtcNow);

        Assert.Equal((ab.UserLowId, ab.UserHighId), (ba.UserLowId, ba.UserHighId));
        Assert.Equal(b, ab.OtherThan(a));
    }
}
