using FleetSync.Modules.Trips.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FleetSync.Modules.Trips.Infrastructure.Persistence;

/// <summary>
/// The Trips module's database context. Everything lives in the PostgreSQL "trips" schema with its own migrations
/// history table, so no other module can depend on these tables directly (ADR-0002).
/// </summary>
internal sealed class TripsDbContext(DbContextOptions<TripsDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "trips";

    /// <summary>Behind "TRP-nnnn". Starts above the numbers the web mocks and the Orders seed data use (decision 9).</summary>
    public const string TripNumberSequence = "trip_number_seq";

    public DbSet<Trip> Trips => Set<Trip>();

    public DbSet<TripAssignment> TripAssignments => Set<TripAssignment>();

    public DbSet<TripEvent> TripEvents => Set<TripEvent>();

    public DbSet<ProofOfDelivery> ProofsOfDelivery => Set<ProofOfDelivery>();

    public DbSet<TripNote> TripNotes => Set<TripNote>();

    public DbSet<TripPickupPhoto> TripPickupPhotos => Set<TripPickupPhoto>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.HasSequence<long>(TripNumberSequence).StartsAt(2300);
        builder.ApplyConfigurationsFromAssembly(typeof(TripsDbContext).Assembly);

        // Every key is a GUID the domain creates itself. Telling EF the database never generates them makes EF insert
        // an assignment or event added to an already-loaded trip instead of trying to update it (same rule as Orders).
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            if (entity.FindPrimaryKey() is { Properties: [{ ClrType: var type } key] } && type == typeof(Guid))
            {
                key.ValueGenerated = ValueGenerated.Never;
            }
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Statuses and types are stored as their names, not numbers (DI-14).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class TripsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", TripsDbContext.Schema));
}
