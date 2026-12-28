using FleetSync.Modules.Trips.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FleetSync.Modules.Trips.Infrastructure.Persistence;

internal sealed class TripConfiguration : IEntityTypeConfiguration<Trip>
{
    public void Configure(EntityTypeBuilder<Trip> builder)
    {
        builder.ToTable("Trips", t =>
        {
            t.HasCheckConstraint("CK_Trips_PlannedWindow", "\"PlannedEnd\" > \"PlannedStart\"");
            t.HasCheckConstraint(
                "CK_Trips_EndOdometerAboveStart", "\"EndOdometerKm\" IS NULL OR \"EndOdometerKm\" > \"StartOdometerKm\"");
        });
        builder.HasKey(t => t.Id);

        builder.Property(t => t.TripNumber).HasMaxLength(20).IsRequired();
        builder.HasIndex(t => t.TripNumber).IsUnique();

        builder.Property(t => t.OrderNumber).HasMaxLength(20).IsRequired();
        builder.Property(t => t.CustomerName).HasMaxLength(200).IsRequired();

        // One order has at most one trip that isn't cancelled (EER Produces 0..1). The database enforces it, so two
        // coordinators creating a trip for the same order at once can't both succeed.
        builder.HasIndex(t => t.OrderId)
            .IsUnique()
            .HasFilter("\"Status\" <> 'Cancelled'")
            .HasDatabaseName("IX_Trips_OrderId_NotCancelled");

        builder.OwnsOne(t => t.Pickup, ConfigureStop);
        builder.Navigation(t => t.Pickup).IsRequired();
        builder.OwnsOne(t => t.Destination, ConfigureStop);
        builder.Navigation(t => t.Destination).IsRequired();

        builder.OwnsOne(t => t.Cargo, cargo =>
        {
            cargo.Property(c => c.Type).HasMaxLength(30);
            cargo.Property(c => c.Description).HasMaxLength(200);
            cargo.Property(c => c.WeightKg).HasPrecision(10, 2);
            cargo.Property(c => c.UnitsDetail).HasMaxLength(100);
            cargo.Property(c => c.Handling).HasMaxLength(200);
            cargo.Property(c => c.Note).HasMaxLength(500);
        });
        builder.Navigation(t => t.Cargo).IsRequired();

        builder.Property(t => t.CoordinatorNote).HasMaxLength(500);
        builder.Property(t => t.PickupHandedOverBy).HasMaxLength(80);
        builder.Property(t => t.PickupSealNumber).HasMaxLength(20);
        builder.Property(t => t.CancellationReason).HasMaxLength(500);
        builder.Property(t => t.CompletionReason).HasMaxLength(500);
        builder.Property(t => t.Version).IsRowVersion();
        builder.Ignore(t => t.Stage);

        // Overlap checks look for a resource's active trips around a window (§5); lists filter by status and day.
        builder.HasIndex(t => new { t.VehicleId, t.PlannedStart });
        builder.HasIndex(t => new { t.DriverUserId, t.PlannedStart });
        builder.HasIndex(t => new { t.MechanicUserId, t.PlannedStart });
        builder.HasIndex(t => new { t.Status, t.PlannedStart });

        builder.HasMany(t => t.Assignments).WithOne().HasForeignKey(a => a.TripId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(t => t.Events).WithOne().HasForeignKey(e => e.TripId).OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureStop<T>(OwnedNavigationBuilder<T, TripStop> stop)
        where T : class
    {
        stop.Property(s => s.Address).HasMaxLength(300);
        stop.Property(s => s.City).HasMaxLength(100);
        stop.Property(s => s.ContactName).HasMaxLength(120);
        stop.Property(s => s.ContactPhone).HasMaxLength(30);
    }
}

internal sealed class TripAssignmentConfiguration : IEntityTypeConfiguration<TripAssignment>
{
    public void Configure(EntityTypeBuilder<TripAssignment> builder)
    {
        builder.ToTable("TripAssignments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Reason).HasMaxLength(500);
        builder.Ignore(a => a.IsCurrent);
        builder.HasIndex(a => new { a.TripId, a.AssignedAt });
    }
}

internal sealed class TripEventConfiguration : IEntityTypeConfiguration<TripEvent>
{
    public void Configure(EntityTypeBuilder<TripEvent> builder)
    {
        builder.ToTable("TripEvents");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Detail).HasMaxLength(500);
        builder.HasIndex(e => new { e.TripId, e.OccurredAt });
    }
}

internal sealed class ProofOfDeliveryConfiguration : IEntityTypeConfiguration<ProofOfDelivery>
{
    public void Configure(EntityTypeBuilder<ProofOfDelivery> builder)
    {
        builder.ToTable("ProofsOfDelivery");
        builder.HasKey(p => p.Id);

        // One per trip (DI-35: trip 1–0..1). Also the database's answer to two submissions at once.
        builder.HasIndex(p => p.TripId).IsUnique();
        builder.HasOne<Trip>().WithOne().HasForeignKey<ProofOfDelivery>(p => p.TripId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(p => p.RecipientName).HasMaxLength(80).IsRequired();
        builder.Property(p => p.Notes).HasMaxLength(500);

        // DI-35: the strokes as JSON, never an uploaded image.
        builder.OwnsOne(p => p.Signature, signature => signature.ToJson());

        builder.HasMany(p => p.Photos).WithOne().HasForeignKey(f => f.ProofOfDeliveryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProofOfDeliveryPhotoConfiguration : IEntityTypeConfiguration<ProofOfDeliveryPhoto>
{
    public void Configure(EntityTypeBuilder<ProofOfDeliveryPhoto> builder)
    {
        builder.ToTable("ProofOfDeliveryPhotos");
        builder.HasKey(f => f.Id);
        builder.HasIndex(f => new { f.ProofOfDeliveryId, f.Position }).IsUnique();
        builder.Property(f => f.StorageKey).HasMaxLength(200).IsRequired();
        builder.Property(f => f.FileName).HasMaxLength(255).IsRequired();
        builder.Property(f => f.ContentType).HasMaxLength(50).IsRequired();
    }
}

internal sealed class TripNoteConfiguration : IEntityTypeConfiguration<TripNote>
{
    public void Configure(EntityTypeBuilder<TripNote> builder)
    {
        builder.ToTable("TripNotes");
        builder.HasKey(n => n.Id);
        builder.HasOne<Trip>().WithMany().HasForeignKey(n => n.TripId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(n => n.Text).HasMaxLength(TripNote.MaxLength).IsRequired();
        // A trip's notes are read oldest first.
        builder.HasIndex(n => new { n.TripId, n.CreatedAt });
    }
}

internal sealed class TripPickupPhotoConfiguration : IEntityTypeConfiguration<TripPickupPhoto>
{
    public void Configure(EntityTypeBuilder<TripPickupPhoto> builder)
    {
        builder.ToTable("TripPickupPhotos");
        builder.HasKey(f => f.Id);
        builder.HasOne<Trip>().WithMany().HasForeignKey(f => f.TripId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(f => new { f.TripId, f.Position }).IsUnique();
        builder.Property(f => f.StorageKey).HasMaxLength(200).IsRequired();
        builder.Property(f => f.FileName).HasMaxLength(255).IsRequired();
        builder.Property(f => f.ContentType).HasMaxLength(50).IsRequired();
    }
}
