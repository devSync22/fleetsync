using Microsoft.EntityFrameworkCore;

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

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.ApplyConfigurationsFromAssembly(typeof(EmailDbContext).Assembly);
    }
}
