using System.Data.Common;
using FleetSync.Modules.Orders.Application;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FleetSync.Modules.Orders.Infrastructure.Persistence;

/// <summary>
/// Publishes <see cref="OrderStatusChanged"/> for every order whose status a save changed (DI-45, issue #73), only once
/// the change is committed:
/// <list type="bullet">
/// <item>a save with no explicit transaction is committed when it returns, so the events go out then;</item>
/// <item>inside an explicit transaction on this context they wait for its commit and are dropped on rollback.</item>
/// </list>
/// It is added to the module's DI-registered context only. The context Trips opens on its own transaction
/// (<see cref="OrdersDbContextOptions.CreateOnTransactionAsync"/>) has no interceptor: those changes are announced by
/// the trip events. Scoped, one per context. Only the async save path is watched; the module saves asynchronously.
/// </summary>
internal sealed class OrderStatusInterceptor(OrderEventPublisher publisher)
    : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly List<OrderStatusChanged> _pending = [];
    private bool _saving;

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        _saving = true;
        if (eventData.Context is { } context)
        {
            _pending.AddRange(Changes(context));
        }

        return ValueTask.FromResult(result);
    }

    public async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        _saving = false;
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            await PublishPendingAsync(cancellationToken);
        }

        return result;
    }

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _saving = false;
        // Nothing was saved, so nothing happened. With an explicit transaction, earlier saves still wait for it.
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            _pending.Clear();
        }

        return Task.CompletedTask;
    }

    public async Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        // The transaction EF opens inside a save commits before SavedChangesAsync, which publishes; only an explicit
        // transaction's commit publishes here.
        if (!_saving)
        {
            await PublishPendingAsync(cancellationToken);
        }
    }

    public Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (!_saving)
        {
            _pending.Clear();
        }

        return Task.CompletedTask;
    }

    private static IEnumerable<OrderStatusChanged> Changes(DbContext context)
    {
        foreach (var entry in context.ChangeTracker.Entries<TransportOrder>())
        {
            var order = entry.Entity;
            if (entry.State == EntityState.Added)
            {
                yield return Event(order, null);
            }
            else if (entry.State == EntityState.Modified)
            {
                var status = entry.Property(o => o.Status);
                if (status.IsModified && !Equals(status.OriginalValue, status.CurrentValue))
                {
                    yield return Event(order, ApiValues.Kebab(status.OriginalValue));
                }
            }
        }
    }

    // The domain sets UpdatedAt with every change, so it is when the status changed.
    private static OrderStatusChanged Event(TransportOrder order, string? previous) =>
        new(order.Id, order.OrderNumber, order.CustomerUserId, previous, ApiValues.Kebab(order.Status), order.UpdatedAt);

    private async Task PublishPendingAsync(CancellationToken cancellationToken)
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var events = _pending.ToList();
        _pending.Clear();
        foreach (var orderEvent in events)
        {
            await publisher.PublishAsync(orderEvent, cancellationToken);
        }
    }
}
