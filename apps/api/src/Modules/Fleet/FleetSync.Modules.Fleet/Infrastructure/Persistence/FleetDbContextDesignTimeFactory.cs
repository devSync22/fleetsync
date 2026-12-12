using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FleetSync.Modules.Fleet.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tools build <see cref="FleetDbContext"/> without starting the API.
/// <c>database update</c> reads <c>ConnectionStrings__FleetSyncDatabase</c>; <c>migrations add</c> and
/// <c>has-pending-model-changes</c> work with the placeholder below.
/// </summary>
internal sealed class FleetDbContextDesignTimeFactory : IDesignTimeDbContextFactory<FleetDbContext>
{
    public FleetDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<FleetDbContext>();
        FleetDbContextOptions.Configure(options, connectionString);
        return new FleetDbContext(options.Options);
    }
}
