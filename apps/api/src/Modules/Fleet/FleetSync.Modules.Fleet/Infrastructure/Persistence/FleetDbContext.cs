using FleetSync.Modules.Fleet.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FleetSync.Modules.Fleet.Infrastructure.Persistence;

/// <summary>
/// The Fleet module's database context. Everything lives in the PostgreSQL "fleet" schema with its own migrations
/// history table, so no other module can depend on these tables directly (ADR-0002).
/// </summary>
internal sealed class FleetDbContext(DbContextOptions<FleetDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "fleet";

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<OdometerReading> OdometerReadings => Set<OdometerReading>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.ApplyConfiguration(new VehicleConfiguration());
        builder.ApplyConfiguration(new OdometerReadingConfiguration());

        // Every key is a GUID the domain creates itself. Telling EF the database never generates them makes EF insert
        // a reading added to an already-loaded vehicle instead of trying to update it (same rule as Orders).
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
    }
}

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable("Vehicles", t =>
        {
            t.HasCheckConstraint("CK_Vehicles_CapacityTonnes", "\"CapacityTonnes\" > 0");
            t.HasCheckConstraint("CK_Vehicles_CurrentOdometerKm", "\"CurrentOdometerKm\" >= 0");
        });
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Plate).HasMaxLength(20).IsRequired();
        builder.HasIndex(v => v.Plate).IsUnique();
        builder.Property(v => v.Make).HasMaxLength(60);
        builder.Property(v => v.Model).HasMaxLength(80).IsRequired();
        builder.Property(v => v.ChassisNumber).HasMaxLength(40);
        builder.HasIndex(v => v.ChassisNumber).IsUnique().HasFilter("\"ChassisNumber\" IS NOT NULL");
        builder.Property(v => v.HomeBase).HasMaxLength(120).IsRequired();
        builder.Property(v => v.CapacityTonnes).HasPrecision(6, 2);
        builder.Property(v => v.Version).IsRowVersion();

        builder.HasIndex(v => v.Status);

        builder.HasMany(v => v.Readings).WithOne().HasForeignKey(r => r.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(v => v.Readings).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class OdometerReadingConfiguration : IEntityTypeConfiguration<OdometerReading>
{
    public void Configure(EntityTypeBuilder<OdometerReading> builder)
    {
        builder.ToTable("OdometerReadings", t =>
            t.HasCheckConstraint("CK_OdometerReadings_ValueKm", "\"ValueKm\" >= 0"));
        builder.HasKey(r => r.Id);
        builder.HasIndex(r => new { r.VehicleId, r.RecordedAt });
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class FleetDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FleetDbContext.Schema));

    /// <summary>
    /// A context on another module's open connection and transaction (trips-availability-plan.md §6): its changes
    /// commit or roll back with that module's. The caller owns the connection; disposing the context leaves it open.
    /// </summary>
    public static async Task<FleetDbContext> CreateOnTransactionAsync(
        System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction is already completed.");

        var options = new DbContextOptionsBuilder<FleetDbContext>();
        options.UseNpgsql(
            connection,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FleetDbContext.Schema));

        var context = new FleetDbContext(options.Options);
        await context.Database.UseTransactionAsync(transaction, cancellationToken);
        return context;
    }
}
