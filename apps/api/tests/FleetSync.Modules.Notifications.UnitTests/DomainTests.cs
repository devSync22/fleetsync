using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;

namespace FleetSync.Modules.Notifications.UnitTests;

public sealed class NotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void New_notification_is_unread()
    {
        var notification = new Notification(Guid.NewGuid(), NotificationType.TripAssigned, "Title", "Body", new NotificationData(), Now);

        Assert.Null(notification.ReadAt);
    }

    [Fact]
    public void Marking_read_twice_keeps_the_first_time()
    {
        var notification = new Notification(Guid.NewGuid(), NotificationType.TripAssigned, "Title", "Body", new NotificationData(), Now);

        notification.MarkRead(Now.AddMinutes(1));
        notification.MarkRead(Now.AddMinutes(5));

        Assert.Equal(Now.AddMinutes(1), notification.ReadAt);
    }
}

public sealed class NotificationPreferenceTests
{
    [Fact]
    public void New_preferences_allow_everything()
    {
        var preference = new NotificationPreference(Guid.NewGuid());

        Assert.All(Enum.GetValues<NotificationType>(), type => Assert.True(preference.Allows(type)));
    }

    [Theory]
    [InlineData(NotificationType.TripAssigned)]
    [InlineData(NotificationType.TripUpdated)]
    [InlineData(NotificationType.TripStarted)]
    [InlineData(NotificationType.TripCancelled)]
    public void Trip_updates_off_blocks_every_trip_type(NotificationType type)
    {
        var preference = new NotificationPreference(Guid.NewGuid());
        preference.Update(tripUpdates: false, chatMessages: true);

        Assert.False(preference.Allows(type));
        Assert.True(preference.Allows(NotificationType.ChatMessage));
    }

    [Fact]
    public void Chat_messages_off_blocks_only_chat()
    {
        var preference = new NotificationPreference(Guid.NewGuid());
        preference.Update(tripUpdates: true, chatMessages: false);

        Assert.False(preference.Allows(NotificationType.ChatMessage));
        Assert.True(preference.Allows(NotificationType.TripAssigned));
    }

    [Fact]
    public void Both_off_still_allows_types_without_a_switch()
    {
        var preference = new NotificationPreference(Guid.NewGuid());
        preference.Update(tripUpdates: false, chatMessages: false);

        Assert.True(preference.Allows(NotificationType.VehicleIssue));
        Assert.True(preference.Allows(NotificationType.Security));
    }
}

public sealed class DevicePushTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Registering_again_moves_the_phone_to_the_new_user()
    {
        var firstUser = Guid.NewGuid();
        var secondUser = Guid.NewGuid();
        var device = new DevicePushToken(firstUser, "ExponentPushToken[abc]", DevicePlatform.Android, Now);

        device.RegisterAgain(secondUser, DevicePlatform.Android, Now.AddDays(1));

        Assert.Equal(secondUser, device.UserId);
        Assert.Equal(Now, device.CreatedAt);
        Assert.Equal(Now.AddDays(1), device.LastSeenAt);
    }

    [Fact]
    public void Deactivated_phone_is_active_again_when_it_registers_again()
    {
        var device = new DevicePushToken(Guid.NewGuid(), "ExponentPushToken[abc]", DevicePlatform.Ios, Now);
        Assert.True(device.IsActive);

        device.Deactivate();
        Assert.False(device.IsActive);

        device.RegisterAgain(device.UserId, DevicePlatform.Ios, Now.AddDays(1));
        Assert.True(device.IsActive);
    }
}
