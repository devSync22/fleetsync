using System.Text.Json;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Notifications.Infrastructure.Persistence;

/// <summary>
/// The Notifications module's database context: schema "notifications" with its own migrations history table,
/// so no other module depends on these tables (ADR-0002). User ids are plain columns, not foreign keys to identity.
/// </summary>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<DevicePushToken> DevicePushTokens => Set<DevicePushToken>();

    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<Notification>(n =>
        {
            n.HasKey(x => x.Id);
            n.Property(x => x.Type).HasConversion<string>().HasMaxLength(50);
            n.Property(x => x.Title).HasMaxLength(200).IsRequired();
            n.Property(x => x.Body).HasMaxLength(1000).IsRequired();
            // Records compare by value, so EF detects changes without a custom comparer.
            n.Property(x => x.Data)
                .HasColumnType("jsonb")
                .HasConversion(
                    d => JsonSerializer.Serialize(d, JsonSerializerOptions.Web),
                    json => JsonSerializer.Deserialize<NotificationData>(json, JsonSerializerOptions.Web) ?? new NotificationData(null, null, null, null, null, null));

            // The bell: one user's newest first.
            n.HasIndex(x => new { x.RecipientUserId, x.CreatedAt });
        });

        builder.Entity<DevicePushToken>(d =>
        {
            d.HasKey(x => x.Id);
            d.Property(x => x.Token).HasMaxLength(255).IsRequired();
            d.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
            d.HasIndex(x => x.Token).IsUnique();
            d.HasIndex(x => x.UserId);
        });

        builder.Entity<NotificationPreference>(p =>
        {
            // No database default for the switches: EF would treat false as "not set" and let the default win.
            // The entity starts both at true instead.
            p.HasKey(x => x.UserId);
        });
    }
}
