using FleetSync.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FleetSync.Modules.Payments.Infrastructure.Persistence;

/// <summary>
/// The Payments module's database context. Everything lives in the PostgreSQL "payments" schema with its own
/// migrations history table, so no other module can depend on these tables directly (ADR-0002).
/// </summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    /// <summary>PostgreSQL schema owned by this module (not one of the schemas Supabase reserves).</summary>
    public const string Schema = "payments";

    /// <summary>Behind "PAY-yyyy-nnnnnn" payment numbers.</summary>
    public const string PaymentNumberSequence = "payment_number_seq";

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentNotification> Notifications => Set<PaymentNotification>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <summary>Behind "INV-yyyy-nnnnnn" invoice numbers (its own sequence, not the order or payment number).</summary>
    public const string InvoiceNumberSequence = "invoice_number_seq";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.HasSequence<long>(PaymentNumberSequence).StartsAt(1);
        builder.HasSequence<long>(InvoiceNumberSequence).StartsAt(1);
        builder.ApplyConfiguration(new PaymentConfiguration());
        builder.ApplyConfiguration(new PaymentNotificationConfiguration());
        builder.ApplyConfiguration(new InvoiceConfiguration());
        builder.ApplyConfiguration(new InvoiceLineConfiguration());
    }

    /// <summary>Conventions for every Payments entity; a configuration can still override one property.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Statuses are stored as their names, not numbers (DI-14).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);

        // Money is LKR with two decimals (DI-27).
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.PaymentNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.PaymentNumber).IsUnique();

        builder.Property(p => p.OrderNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => p.OrderNumber);

        // At most one open attempt per order (plan §5.3): two checkouts racing can't both create one.
        builder.HasIndex(p => p.OrderId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Pending'")
            .HasDatabaseName("IX_Payments_OrderId_Pending");

        builder.HasIndex(p => new { p.CustomerCompanyId, p.CreatedAt });

        builder.Property(p => p.PickupCity).HasMaxLength(100).IsRequired();
        builder.Property(p => p.DestinationCity).HasMaxLength(100).IsRequired();
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();

        // One PayHere payment can't be attached to two attempts.
        builder.Property(p => p.PayHerePaymentId).HasMaxLength(PaymentFieldLengths.PayHerePaymentId);
        builder.HasIndex(p => p.PayHerePaymentId).IsUnique().HasFilter("\"PayHerePaymentId\" IS NOT NULL");

        builder.Property(p => p.StatusMessage).HasMaxLength(PaymentFieldLengths.StatusMessage);
        builder.Property(p => p.Method).HasMaxLength(PaymentFieldLengths.Method);
        builder.Property(p => p.CardLast4).HasMaxLength(4);

        builder.Property(p => p.Version).IsRowVersion();
    }
}

internal sealed class PaymentNotificationConfiguration : IEntityTypeConfiguration<PaymentNotification>
{
    public void Configure(EntityTypeBuilder<PaymentNotification> builder)
    {
        builder.ToTable("PaymentNotifications");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();

        builder.Property(n => n.PayHereOrderId).HasMaxLength(PaymentFieldLengths.NotifiedId);
        builder.Property(n => n.PayHerePaymentId).HasMaxLength(PaymentFieldLengths.NotifiedId);
        builder.Property(n => n.StatusCode).HasMaxLength(PaymentFieldLengths.NotifiedCode);
        builder.Property(n => n.Amount).HasMaxLength(PaymentFieldLengths.NotifiedAmount);
        builder.Property(n => n.Currency).HasMaxLength(PaymentFieldLengths.NotifiedCode);
        builder.Property(n => n.Reason).HasMaxLength(PaymentFieldLengths.Reason);

        builder.HasIndex(n => n.PaymentId);
        builder.HasIndex(n => n.ReceivedAt);
    }
}

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.InvoiceNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(i => i.InvoiceNumber).IsUnique();

        // Never two invoices for one payment, nor for one order: the database enforces it even when two issuers race.
        builder.HasIndex(i => i.PaymentId).IsUnique();
        builder.HasIndex(i => i.OrderId).IsUnique();

        builder.Property(i => i.PaymentNumber).HasMaxLength(20).IsRequired();
        builder.Property(i => i.OrderNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(i => new { i.CustomerCompanyId, i.IssuedAt });

        builder.Property(i => i.Currency).HasMaxLength(3).IsRequired();
        builder.Property(i => i.BilledCompanyName).HasMaxLength(200).IsRequired();
        builder.Property(i => i.BilledContactName).HasMaxLength(200).IsRequired();
        builder.Property(i => i.BilledEmail).HasMaxLength(256).IsRequired();
        builder.Property(i => i.PickupAddress).HasMaxLength(300).IsRequired();
        builder.Property(i => i.PickupCity).HasMaxLength(100).IsRequired();
        builder.Property(i => i.DestinationAddress).HasMaxLength(300).IsRequired();
        builder.Property(i => i.DestinationCity).HasMaxLength(100).IsRequired();
        builder.Property(i => i.CargoType).HasMaxLength(500).IsRequired();
        builder.Property(i => i.QuotationNumber).HasMaxLength(20).IsRequired();
        builder.Property(i => i.CardBrand).HasMaxLength(20);
        builder.Property(i => i.CardLast4).HasMaxLength(4);

        builder.HasMany(i => i.Lines)
            .WithOne()
            .HasForeignKey(l => l.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(i => i.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class InvoiceLineConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> builder)
    {
        builder.ToTable("InvoiceLines");
        builder.HasKey(l => new { l.InvoiceId, l.SortOrder });
        builder.Property(l => l.SortOrder).ValueGeneratedNever();
        builder.Property(l => l.Label).HasMaxLength(200).IsRequired();
        builder.Property(l => l.Detail).HasMaxLength(300);
    }
}

/// <summary>Npgsql settings shared by runtime and design-time registration.</summary>
internal static class PaymentsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PaymentsDbContext.Schema));
}

/// <summary>
/// Lets the dotnet-ef tools build <see cref="PaymentsDbContext"/> without starting the API.
/// <c>database update</c> reads <c>ConnectionStrings__FleetSyncDatabase</c>; <c>migrations add</c> and
/// <c>has-pending-model-changes</c> work with the placeholder below.
/// </summary>
internal sealed class PaymentsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__FleetSyncDatabase")
            ?? "Host=127.0.0.1;Port=5432;Database=fleetsync_dev;Username=fleetsync";

        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        PaymentsDbContextOptions.Configure(options, connectionString);
        return new PaymentsDbContext(options.Options);
    }
}
