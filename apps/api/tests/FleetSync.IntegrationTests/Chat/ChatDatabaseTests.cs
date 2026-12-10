using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>The chat schema against PostgreSQL: migration applied, one thread per pair per order (DI-37).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ChatDatabaseTests(AuthApiFactory factory)
{
    [Fact]
    public async Task Chat_migrations_are_applied()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Contains(await db.Database.GetAppliedMigrationsAsync(), id => id.EndsWith("_AddChatModule", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Same_pair_on_the_same_order_cannot_get_a_second_thread_in_either_direction()
    {
        var (orderId, a, b) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await AddAsync(new ChatConversation(orderId, "ORD-T1", a, b, DateTimeOffset.UtcNow));

        // B → A is the same pair once sorted, so the unique index rejects it.
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            AddAsync(new ChatConversation(orderId, "ORD-T1", b, a, DateTimeOffset.UtcNow)));

        // The same two people on another order get their own thread.
        await AddAsync(new ChatConversation(Guid.NewGuid(), "ORD-T2", a, b, DateTimeOffset.UtcNow));
    }

    private async Task AddAsync(ChatConversation conversation)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();
    }
}
