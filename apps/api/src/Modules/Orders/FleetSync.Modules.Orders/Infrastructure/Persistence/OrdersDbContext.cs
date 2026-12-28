using FleetSync.Modules.Orders.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Infrastructure.Persistence;

/// <summary>
/// The Orders module's database context. Everything lives in the PostgreSQL "orders" schema with its own
/// migrations history table, so no other module can depend on these tables directly (ADR-0002).
/// </summary>
internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "orders";

    /// <summary>
    /// Behind "ORD-nnnn" for orders customers place. Starts above the numbers the Development seed data uses.
    /// </summary>
    public const string OrderNumberSequence = "order_number_seq";

    /// <summary>Behind "QT-yyyy-nnnn" quotation numbers.</summary>
    public const string QuotationNumberSequence = "quotation_number_seq";

    public DbSet<TransportOrder> Orders => Set<TransportOrder>();

    public DbSet<FareQuotation> Quotations => Set<FareQuotation>();

    public DbSet<OrderEvent> OrderEvents => Set<OrderEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.HasSequence<long>(OrderNumberSequence).StartsAt(1100);
        builder.HasSequence<long>(QuotationNumberSequence).StartsAt(1);
        builder.ApplyConfigurationsFromAssembly(typeof(OrdersDbContext).Assembly);

        // Every key is a GUID the domain creates itself (Guid.CreateVersion7). Telling EF the database never
        // generates them makes EF insert a quotation or event added to an already-loaded order; otherwise a set key
        // looks like an existing row, EF updates instead of inserting, and the save fails as a concurrency conflict.
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            if (entity.FindPrimaryKey() is { Properties: [{ ClrType: var type } key] } && type == typeof(Guid))
            {
                key.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
            }
        }
    }

    /// <summary>Conventions for every Orders entity; a configuration can still override one property.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Statuses and types are stored as their names, not numbers (DI-14).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);

        // Money is LKR with two decimals (DI-27).
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class OrdersDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OrdersDbContext.Schema));

    /// <summary>
    /// A context on another module's open connection and transaction (trips-availability-plan.md §6): its changes
    /// commit or roll back with that module's. The caller owns the connection; disposing the context leaves it open.
    /// </summary>
    public static async Task<OrdersDbContext> CreateOnTransactionAsync(
        System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction is already completed.");

        var options = new DbContextOptionsBuilder<OrdersDbContext>();
        options.UseNpgsql(
            connection,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", OrdersDbContext.Schema));

        var context = new OrdersDbContext(options.Options);
        await context.Database.UseTransactionAsync(transaction, cancellationToken);
        return context;
    }
}
