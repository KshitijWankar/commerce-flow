using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Persistence;

// One stock item per call. Multi-line checkout orchestration is a later use case.
public sealed class SqlInventoryReservations(IDbContextFactory<CommerceFlowDbContext> factory)
{
    public async Task<bool> TryReserveAsync(Guid reservationId, Guid orderId, Guid inventoryItemId,
        int quantity, DateTimeOffset now, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Load the ledger required by the existing domain duplicate-ID rule.
        var stock = await db.InventoryItems
            .FromSqlInterpolated($"SELECT * FROM [inventory].[InventoryItems] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {inventoryItemId}")
            .Include(x => x.Movements)
            .SingleAsync(x => x.Id == inventoryItemId, cancellationToken);
        if (stock.Available < quantity) return false;
        var reservation = stock.Reserve(reservationId, orderId, quantity, now, lifetime);
        db.Reservations.Add(reservation);
        try
        {
            // Update locks serialize reservations for this stock row until commit.
            // SQL's UPDATE also includes rowversion. Only one stale
            // contender can change the last unit; all inserts roll back on conflict.
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }
}


