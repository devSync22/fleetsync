using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Notifications;

/// <summary>INotificationSender against PostgreSQL: one row per recipient, switched-off types not stored (KAN-349 option B).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class NotificationSenderTests(AuthApiFactory factory)
{
    [Fact]
    public async Task Notifications_migrations_are_applied()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Contains(await db.Database.GetAppliedMigrationsAsync(), id => id.EndsWith("_AddNotificationsModule", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stores_one_notification_per_recipient_with_its_data()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var data = new NotificationData(TripId: Guid.NewGuid(), TripNumber: "TRP-2208");

        // The same recipient twice still gets one notification.
        await SendAsync(NotificationType.TripAssigned, data, first, second, first);

        var rows = await RowsForAsync(first, second);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, n => Assert.Equal(data, n.Data));
        Assert.All(rows, n => Assert.Null(n.ReadAt));
    }

    [Fact]
    public async Task Switched_off_type_is_not_stored_for_that_recipient_only()
    {
        var (chatOff, everythingOn) = (Guid.NewGuid(), Guid.NewGuid());
        await SetPreferencesAsync(chatOff, tripUpdates: true, chatMessages: false);

        await SendAsync(NotificationType.ChatMessage, new NotificationData(), chatOff, everythingOn);

        var rows = await RowsForAsync(chatOff, everythingOn);
        Assert.Equal(everythingOn, Assert.Single(rows).RecipientUserId);
    }

    [Fact]
    public async Task Type_without_a_switch_is_always_stored()
    {
        var everythingOff = Guid.NewGuid();
        await SetPreferencesAsync(everythingOff, tripUpdates: false, chatMessages: false);

        await SendAsync(NotificationType.ServiceOverdue, new NotificationData(), everythingOff);

        Assert.Single(await RowsForAsync(everythingOff));
    }

    [Fact]
    public async Task Without_the_in_app_channel_nothing_is_stored()
    {
        var user = Guid.NewGuid();

        await SendAsync(NotificationType.TripAssigned, new NotificationData(), [user], NotificationChannels.Push);

        Assert.Empty(await RowsForAsync(user));
    }

    private Task SendAsync(NotificationType type, NotificationData data, params Guid[] recipients) =>
        SendAsync(type, data, recipients, NotificationChannels.InApp);

    private async Task SendAsync(NotificationType type, NotificationData data, Guid[] recipients, NotificationChannels channels)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationSender>()
            .SendAsync(new NotificationRequest(recipients, type, "Title", "Body", data, channels));
    }

    private async Task SetPreferencesAsync(Guid userId, bool tripUpdates, bool chatMessages)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var preference = new NotificationPreference(userId);
        preference.Update(tripUpdates, chatMessages);
        db.NotificationPreferences.Add(preference);
        await db.SaveChangesAsync();
    }

    private async Task<List<Notification>> RowsForAsync(params Guid[] userIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>()
            .Notifications.Where(n => userIds.Contains(n.RecipientUserId)).ToListAsync();
    }
}
