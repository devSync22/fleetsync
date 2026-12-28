using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FleetSync.Modules.Email.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tools build <see cref="EmailDbContext"/> without starting the API.
/// <c>database update</c> uses <c>ConnectionStrings__FleetSyncDatabase</c>; model-only commands use the placeholder.
/// </summary>
internal sealed class EmailDbContextDesignTimeFactory : IDesignTimeDbContextFactory<EmailDbContext>
{
    public EmailDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<EmailDbContext>();
        EmailDbContextOptions.Configure(options, connectionString);
        return new EmailDbContext(options.Options);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class EmailDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", EmailDbContext.Schema));
}
