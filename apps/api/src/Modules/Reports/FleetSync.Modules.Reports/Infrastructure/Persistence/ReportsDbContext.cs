using FleetSync.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FleetSync.Modules.Reports.Infrastructure.Persistence;

/// <summary>
/// The Reports module's database context. Everything lives in the PostgreSQL "reports" schema with its own migrations
/// history table, so no other module depends on these tables (ADR-0002).
/// </summary>
internal sealed class ReportsDbContext(DbContextOptions<ReportsDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "reports";

    public DbSet<ReportExport> ReportExports => Set<ReportExport>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.ApplyConfiguration(new ReportExportConfiguration());
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Types and formats are stored as their names, not numbers (DI-14).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }
}

internal sealed class ReportExportConfiguration : IEntityTypeConfiguration<ReportExport>
{
    public void Configure(EntityTypeBuilder<ReportExport> builder)
    {
        builder.ToTable("ReportExports", t =>
            t.HasCheckConstraint("CK_ReportExports_Period", "\"PeriodTo\" >= \"PeriodFrom\""));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.Title).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Base).HasMaxLength(120);
        builder.Property(e => e.FileName).HasMaxLength(200).IsRequired();
        builder.Property(e => e.ContentType).HasMaxLength(120).IsRequired();
        builder.Property(e => e.Content).IsRequired();
        builder.Property(e => e.CreatedByName).HasMaxLength(200).IsRequired();

        // Recent exports, newest first.
        builder.HasIndex(e => e.CreatedAt);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class ReportsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ReportsDbContext.Schema));
}

/// <summary>
/// Lets the dotnet-ef tools build <see cref="ReportsDbContext"/> without starting the API.
/// <c>database update</c> reads <c>ConnectionStrings__FleetSyncDatabase</c>; <c>migrations add</c> and
/// <c>has-pending-model-changes</c> work with the placeholder below.
/// </summary>
internal sealed class ReportsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ReportsDbContext>
{
    public ReportsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<ReportsDbContext>();
        ReportsDbContextOptions.Configure(options, connectionString);
        return new ReportsDbContext(options.Options);
    }
}
