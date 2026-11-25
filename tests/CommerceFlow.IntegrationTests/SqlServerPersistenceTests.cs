using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class SqlServerPersistenceTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private sealed record Scenario(Guid StockId, Guid VariantId, Guid FirstOrderId, Guid SecondOrderId);

    private async Task<Scenario> CreateScenario(int available = 1)
    {
        await using var db = fixture.CreateDbContext();
        var key = Guid.NewGuid().ToString("N");
        var category = new Category(Guid.NewGuid(), "Test category", "category-" + key);
        var product = new Product(Guid.NewGuid(), category.Id, "Keyboard", "keyboard-" + key, "SQL test product");
        var variant = new ProductVariant(Guid.NewGuid(), product.Id, "SKU-" + key, "Keyboard", 1234.50m);
        var stock = new InventoryItem(Guid.NewGuid(), variant.Id, available, Now);
        Order MakeOrder() => new(Guid.NewGuid(), Guid.NewGuid(), [OrderItem.Snapshot(variant, 1)], Now,
            new ShippingAddress("Test Customer", "12 Demo Road", null, "Pune", "Maharashtra", "411001", "IN"));
        var first = MakeOrder();
        var second = MakeOrder();
        db.AddRange(category, product, variant, stock, first, second);
        await db.SaveChangesAsync();
        return new(stock.Id, variant.Id, first.Id, second.Id);
    }

    private static void AssertLedger(InventoryItem stock)
    {
        Assert.Equal((long)stock.Available, stock.Movements.Sum(x => (long)x.AvailableDelta));
        Assert.Equal((long)stock.Reserved, stock.Movements.Sum(x => (long)x.ReservedDelta));
        Assert.Equal((long)stock.Sold, stock.Movements.Sum(x => (long)x.SoldDelta));
    }

    [Fact]
    public async Task Migrations_apply_and_can_be_applied_again()
    {
        await using var db = fixture.CreateDbContext();
        Assert.True(await db.Database.CanConnectAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Shipping_lines_and_history_round_trip_without_following_price_changes()
    {
        var scenario = await CreateScenario();
        await using (var db = fixture.CreateDbContext())
        {
            var variant = await db.Variants.SingleAsync(x => x.Id == scenario.VariantId);
            variant.ChangePrice(2000m);
            await db.SaveChangesAsync();
        }
        await using var read = fixture.CreateDbContext();
        var order = await read.Orders.Include(x => x.Items).Include(x => x.History)
            .SingleAsync(x => x.Id == scenario.FirstOrderId);
        Assert.Equal(1234.50m, order.Total);
        Assert.Equal("12 Demo Road", order.ShippingAddress.Line1);
        Assert.Equal("IN", order.ShippingAddress.CountryCode);
        Assert.Single(order.Items);
        Assert.Single(order.History);
        Assert.Equal($"customer:{order.CustomerId:N}", order.History[0].Actor);
        order.TransitionTo(OrderStatus.Cancelled, "SQL cancellation", Now.AddMinutes(1));
        await read.SaveChangesAsync();
        await using var verify = fixture.CreateDbContext();
        var reloaded = await verify.Orders.Include(x => x.History)
            .SingleAsync(x => x.Id == order.Id);
        Assert.Equal(OrderStatus.Cancelled, reloaded.Status);
        Assert.Equal(2, reloaded.History.Count);
    }

    [Fact]
    public async Task Concurrent_last_unit_requests_have_exactly_one_winner()
    {
        var scenario = await CreateScenario();
        var store = new SqlInventoryReservations(fixture);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Buy(Guid orderId)
        {
            await start.Task;
            return await store.TryReserveAsync(Guid.NewGuid(), orderId, scenario.StockId, 1,
                Now.AddSeconds(1), TimeSpan.FromMinutes(10));
        }
        var first = Buy(scenario.FirstOrderId);
        var second = Buy(scenario.SecondOrderId);
        start.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Single(results.Where(success => success));
        await using var read = fixture.CreateDbContext();
        var stock = await read.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        Assert.Equal((0, 1, 0), (stock.Available, stock.Reserved, stock.Sold));
        Assert.Equal(1, await read.Reservations.CountAsync(x => x.InventoryItemId == stock.Id));
        Assert.Equal(2, stock.Movements.Count);
        AssertLedger(stock);
    }

    [Theory]
    [InlineData("capture", 0, 0, 1, ReservationStatus.Captured)]
    [InlineData("release", 1, 0, 0, ReservationStatus.Released)]
    [InlineData("expire", 1, 0, 0, ReservationStatus.Expired)]
    public async Task Terminal_action_round_trips_and_replay_preserves_ledger(
        string action, int available, int reserved, int sold, ReservationStatus expectedStatus)
    {
        var scenario = await CreateScenario();
        var reservationId = Guid.NewGuid();
        var store = new SqlInventoryReservations(fixture);
        Assert.True(await store.TryReserveAsync(reservationId, scenario.FirstOrderId, scenario.StockId,
            1, Now, TimeSpan.FromMinutes(10)));
        async Task<bool> Act()
        {
            await using var db = fixture.CreateDbContext();
            var stock = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
            var reservation = await db.Reservations.SingleAsync(x => x.Id == reservationId);
            var result = action switch
            {
                "capture" => reservation.Capture(stock, Now.AddMinutes(1)),
                "release" => reservation.Release(stock, Now.AddMinutes(1)),
                _ => reservation.Expire(stock, Now.AddMinutes(10))
            };
            await db.SaveChangesAsync();
            return result;
        }
        Assert.True(await Act());
        Assert.False(await Act());
        await using var read = fixture.CreateDbContext();
        var final = await read.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        Assert.Equal((available, reserved, sold), (final.Available, final.Reserved, final.Sold));
        Assert.Equal(3, final.Movements.Count);
        Assert.Equal(expectedStatus, (await read.Reservations.SingleAsync(x => x.Id == reservationId)).Status);
        AssertLedger(final);
    }

    [Fact]
    public async Task Database_constraint_rejects_negative_stock()
    {
        var scenario = await CreateScenario();
        await using var db = fixture.CreateDbContext();
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [inventory].[InventoryItems] SET [Available] = -1 WHERE [Id] = {scenario.StockId}"));
        Assert.Equal(547, error.Number);
        var stock = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        Assert.Equal(1, stock.Available);
        AssertLedger(stock);
    }

    [Fact]
    public async Task Stale_inventory_snapshot_rolls_back_reservation_and_ledger_inserts()
    {
        var scenario = await CreateScenario();
        await using var first = fixture.CreateDbContext();
        await using var second = fixture.CreateDbContext();
        var a = await first.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        var b = await second.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        first.Reservations.Add(a.Reserve(Guid.NewGuid(), scenario.FirstOrderId, 1, Now, TimeSpan.FromMinutes(10)));
        second.Reservations.Add(b.Reserve(Guid.NewGuid(), scenario.SecondOrderId, 1, Now, TimeSpan.FromMinutes(10)));
        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await using var read = fixture.CreateDbContext();
        var stock = await read.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        Assert.Equal(1, await read.Reservations.CountAsync(x => x.InventoryItemId == stock.Id));
        Assert.Equal(2, stock.Movements.Count);
        AssertLedger(stock);
    }

    [Fact]
    public async Task Failed_foreign_key_write_rolls_back_stock_and_ledger()
    {
        var scenario = await CreateScenario();
        var store = new SqlInventoryReservations(fixture);
        await Assert.ThrowsAsync<DbUpdateException>(() => store.TryReserveAsync(Guid.NewGuid(), Guid.NewGuid(),
            scenario.StockId, 1, Now, TimeSpan.FromMinutes(10)));
        await using var read = fixture.CreateDbContext();
        var stock = await read.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == scenario.StockId);
        Assert.Equal((1, 0, 0), (stock.Available, stock.Reserved, stock.Sold));
        Assert.Single(stock.Movements);
        Assert.Empty(await read.Reservations.Where(x => x.InventoryItemId == stock.Id).ToListAsync());
        AssertLedger(stock);
    }

    [Fact]
    public async Task Seed_rerun_preserves_modified_prices_and_records_one_opening_balance()
    {
        var variantId = Guid.Parse("30000000-0000-0000-0000-000000000001");
        var stockId = Guid.Parse("40000000-0000-0000-0000-000000000001");
        await using (var db = fixture.CreateDbContext())
        {
            await DevelopmentCatalogSeeder.SeedAsync(db, TimeProvider.System);
            var variant = await db.Variants.SingleAsync(x => x.Id == variantId);
            variant.ChangePrice(777m);
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateDbContext())
            await DevelopmentCatalogSeeder.SeedAsync(db, TimeProvider.System);
        await using var read = fixture.CreateDbContext();
        Assert.Equal(777m, (await read.Variants.SingleAsync(x => x.Id == variantId)).Price);
        var stock = await read.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == stockId);
        Assert.Single(stock.Movements);
        AssertLedger(stock);
    }
}

