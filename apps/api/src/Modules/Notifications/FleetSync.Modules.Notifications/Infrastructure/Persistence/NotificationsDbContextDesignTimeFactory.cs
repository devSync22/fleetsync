using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FleetSync.Modules.Notifications.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tools build <see cref="NotificationsDbContext"/> without starting the API.
/// <c>database update</c> uses <c>ConnectionStrings__FleetSyncDatabase</c>; model-only commands use the placeholder.
/// </summary>
internal sealed class NotificationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<NotificationsDbContext>();
        NotificationsDbContextOptions.Configure(options, connectionString);
        return new NotificationsDbContext(options.Options);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class NotificationsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", NotificationsDbContext.Schema));
}
