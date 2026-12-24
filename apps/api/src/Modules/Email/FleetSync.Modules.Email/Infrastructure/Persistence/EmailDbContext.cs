using FleetSync.Modules.Email.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FleetSync.Modules.Email.Infrastructure.Persistence;

/// <summary>
/// The Email module's database context: schema "email" with its own migrations history table,
/// so no other module depends on these tables (ADR-0002). User and document ids are plain columns,
/// not cross-schema foreign keys.
/// </summary>
internal sealed class EmailDbContext(DbContextOptions<EmailDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "email";

    public DbSet<EmailLog> EmailLogs => Set<EmailLog>();

    public DbSet<EmailAttachment> EmailAttachments => Set<EmailAttachment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.ApplyConfigurationsFromAssembly(typeof(EmailDbContext).Assembly);

        // Domain entities generate GUID v7 keys themselves; tell EF Core the database never generates them
        // so adding an attachment to an existing log issues an INSERT rather than an UPDATE.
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
        // Enums are stored as their names, not numbers (DI-14).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
    }
}
