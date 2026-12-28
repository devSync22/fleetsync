using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FleetSync.Modules.Chat.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tools build <see cref="ChatDbContext"/> without starting the API.
/// <c>database update</c> uses <c>ConnectionStrings__FleetSyncDatabase</c>; model-only commands use the placeholder.
/// </summary>
internal sealed class ChatDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ChatDbContext>
{
    public ChatDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<ChatDbContext>();
        ChatDbContextOptions.Configure(options, connectionString);
        return new ChatDbContext(options.Options);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class ChatDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ChatDbContext.Schema));
}
