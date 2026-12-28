using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FleetSync.Modules.Trips.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tools build <see cref="TripsDbContext"/> without starting the API.
/// <c>database update</c> reads <c>ConnectionStrings__FleetSyncDatabase</c>; <c>migrations add</c> and
/// <c>has-pending-model-changes</c> work with the placeholder below.
/// </summary>
internal sealed class TripsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<TripsDbContext>
{
    public TripsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<TripsDbContext>();
        TripsDbContextOptions.Configure(options, connectionString);
        return new TripsDbContext(options.Options);
    }
}
