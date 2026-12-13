using System.Diagnostics;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Notifications;

/// <summary>
/// INotificationSender → queue → worker → (fake) Expo, end to end against PostgreSQL. Push:Enabled is false here;
/// it only stops the real Expo client, so the queue and worker still run. To prove a push did NOT go out, a later
/// allowed push ("sentinel") is awaited: the queue is first-in-first-out with one reader, so anything sent before it
/// has been handled by then.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PushDeliveryTests(AuthApiFactory factory)
{
    private const NotificationChannels InAppAndPush = NotificationChannels.InApp | NotificationChannels.Push;

    [Fact]
    public async Task A_saved_notification_is_pushed_to_each_active_device_and_skips_inactive_ones()
    {
        var user = Guid.NewGuid();
        var (phone, tablet, inactive) = (await AddDeviceAsync(user), await AddDeviceAsync(user), await AddDeviceAsync(user, active: false));
        var data = new NotificationData(TripId: Guid.NewGuid(), TripNumber: "TRP-2208");

        await SendAsync(NotificationType.TripAssigned, InAppAndPush, data, user);
        await WaitForPushAsync(phone);
        await WaitForPushAsync(tablet);

        // Every device of one notification goes out in the same worker batch, so the inactive one is settled.
        Assert.Empty(factory.Pushes.SentTo(inactive));

        var push = Assert.Single(factory.Pushes.SentTo(phone));
        var saved = await SingleNotificationAsync(user);
        Assert.Equal("Title", push.Title);
        Assert.Equal(saved.Id, push.Data["notificationId"]);
        Assert.Equal("trip-assigned", push.Data["type"]);
        Assert.Equal(user, push.Data["userId"]);
        Assert.Equal("TRP-2208", push.Data["tripNumber"]?.ToString());
        Assert.False(push.Data.ContainsKey("orderId")); // nulls are left out
    }

    [Fact]
    public async Task A_switched_off_type_is_neither_stored_nor_pushed()
    {
        var user = Guid.NewGuid();
        var phone = await AddDeviceAsync(user);
        await TurnOffTripUpdatesAsync(user);

        await SendAsync(NotificationType.TripAssigned, InAppAndPush, new NotificationData(), user);
        await SendSentinelAsync(user, phone);

        Assert.DoesNotContain(factory.Pushes.SentTo(phone), m => (string?)m.Data["type"] == "trip-assigned");
        Assert.Equal(NotificationType.ServiceOverdue, (await SingleNotificationAsync(user)).Type);
    }

    [Fact]
    public async Task Without_the_push_channel_nothing_is_pushed()
    {
        var user = Guid.NewGuid();
        var phone = await AddDeviceAsync(user);

        await SendAsync(NotificationType.TripAssigned, NotificationChannels.InApp, new NotificationData(), user);
        await SendSentinelAsync(user, phone);

        Assert.Single(factory.Pushes.SentTo(phone)); // the sentinel only
    }

    [Fact]
    public async Task A_device_Expo_reports_as_not_registered_is_deactivated_and_skipped_next_time()
    {
        var user = Guid.NewGuid();
        var (gone, phone) = (await AddDeviceAsync(user), await AddDeviceAsync(user));
        factory.Pushes.MarkNotRegistered(gone);

        await SendAsync(NotificationType.TripAssigned, InAppAndPush, new NotificationData(), user);
        await WaitForPushAsync(gone);
        await WaitUntilAsync(async () => !(await DeviceAsync(gone)).IsActive);

        Assert.True((await DeviceAsync(phone)).IsActive);

        await SendSentinelAsync(user, phone);
        Assert.Single(factory.Pushes.SentTo(gone)); // the first push only
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private async Task SendAsync(NotificationType type, NotificationChannels channels, NotificationData data, params Guid[] recipients)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationSender>()
            .SendAsync(new NotificationRequest(recipients, type, "Title", "Body", data, channels));
    }

    /// <summary>A type with no switch, pushed after the thing under test; once it arrives, earlier pushes are settled.</summary>
    private async Task SendSentinelAsync(Guid user, string token)
    {
        var before = factory.Pushes.SentTo(token).Count;
        await SendAsync(NotificationType.ServiceOverdue, InAppAndPush, new NotificationData(), user);
        await WaitUntilAsync(() => Task.FromResult(factory.Pushes.SentTo(token).Count > before));
    }

    private Task WaitForPushAsync(string token) => WaitUntilAsync(() => Task.FromResult(factory.Pushes.SentTo(token).Count > 0));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "The push worker didn't get there within 10 s.");
            await Task.Delay(25);
        }
    }

    private async Task<string> AddDeviceAsync(Guid user, bool active = true)
    {
        var device = new DevicePushToken(user, $"ExponentPushToken[{Guid.NewGuid():N}]", DevicePlatform.Android, DateTimeOffset.UtcNow);
        if (!active)
        {
            device.Deactivate();
        }

        await WithDbAsync(db =>
        {
            db.DevicePushTokens.Add(device);
            return db.SaveChangesAsync();
        });
        return device.Token;
    }

    private Task TurnOffTripUpdatesAsync(Guid user) =>
        WithDbAsync(db =>
        {
            var preference = new NotificationPreference(user);
            preference.Update(tripUpdates: false, chatMessages: true);
            db.NotificationPreferences.Add(preference);
            return db.SaveChangesAsync();
        });

    private Task<DevicePushToken> DeviceAsync(string token) =>
        WithDbAsync(db => db.DevicePushTokens.AsNoTracking().SingleAsync(d => d.Token == token));

    private Task<Notification> SingleNotificationAsync(Guid user) =>
        WithDbAsync(db => db.Notifications.AsNoTracking().SingleAsync(n => n.RecipientUserId == user));

    private async Task<T> WithDbAsync<T>(Func<NotificationsDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<NotificationsDbContext>());
    }
}
