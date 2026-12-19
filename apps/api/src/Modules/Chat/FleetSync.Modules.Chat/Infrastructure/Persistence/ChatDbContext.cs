using FleetSync.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Chat.Infrastructure.Persistence;

/// <summary>
/// The Chat module's database context: schema "chat" with its own migrations history table (ADR-0002).
/// User and order ids are plain columns, not foreign keys to other modules' tables.
/// </summary>
internal sealed class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    public const string Schema = "chat";

    public DbSet<ChatConversation> Conversations => Set<ChatConversation>();

    public DbSet<ChatMessage> Messages => Set<ChatMessage>();

    public DbSet<ChatRoom> Rooms => Set<ChatRoom>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<ChatRoom>(r =>
        {
            r.ToTable("ChatRooms");
            r.HasKey(x => x.OrderId);
            r.Property(x => x.OrderId).ValueGeneratedNever();
            r.Property(x => x.OrderNumber).HasMaxLength(30).IsRequired();
            r.Property(x => x.TripNumber).HasMaxLength(30).IsRequired();
            r.Property(x => x.CustomerName).HasMaxLength(200).IsRequired();
            r.Property(x => x.OrderStatus).HasMaxLength(30).IsRequired();
            r.Property(x => x.TripStatus).HasMaxLength(30).IsRequired();

            r.HasIndex(x => x.OrderNumber).IsUnique();
            // "My rooms" looks the user up in any of the four roles.
            r.HasIndex(x => x.CustomerUserId);
            r.HasIndex(x => x.CoordinatorUserId);
            r.HasIndex(x => x.DriverUserId);
            r.HasIndex(x => x.MechanicUserId);
        });

        builder.Entity<ChatConversation>(c =>
        {
            c.ToTable("ChatConversations");
            c.HasKey(x => x.Id);
            c.Property(x => x.OrderNumber).HasMaxLength(30).IsRequired();

            // One thread per pair per order (DI-37); the pair is stored sorted.
            c.HasIndex(x => new { x.OrderId, x.UserLowId, x.UserHighId }).IsUnique();
            // "My threads": the rooms list looks a user up on either side of the pair.
            c.HasIndex(x => x.UserLowId);
            c.HasIndex(x => x.UserHighId);
        });

        builder.Entity<ChatMessage>(m =>
        {
            m.ToTable("ChatMessages");
            m.HasKey(x => x.Id);
            m.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            m.Property(x => x.Text).HasMaxLength(ChatMessage.MaxTextLength).IsRequired();
            m.Ignore(x => x.Status);

            m.HasOne<ChatConversation>()
                .WithMany()
                .HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Safe retry: the same sender can't store the same clientMessageId twice.
            m.HasIndex(x => new { x.SenderId, x.ClientMessageId }).IsUnique();
            // Thread history, newest first, paged back with "before".
            m.HasIndex(x => new { x.ConversationId, x.SentAt });
        });
    }
}
