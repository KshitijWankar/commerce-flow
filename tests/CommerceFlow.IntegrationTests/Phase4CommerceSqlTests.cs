using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Commerce;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class Phase4CommerceSqlTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
    private sealed record Scenario(Guid Customer, Guid[] Variants, Guid[] Stocks, Clock Clock, SqlCommerce Commerce);
    private static string Key() => Guid.NewGuid().ToString("N");
    private static readonly ShippingDto Address = new("Demo Customer", "12 Demo Road", null, "Pune", "Maharashtra", "411001", "IN");
    private static CheckoutRequest Request(CartDto cart) => new(Key(), cart.Version, cart.Quote, Address);

    private async Task<Scenario> Create(int available = 5, int lines = 1, decimal price = 123.45m)
    {
        var clock = new Clock();
        await using var db = fixture.CreateDbContext();
        var suffix = Key();
        var category = new Category(Guid.NewGuid(), "Commerce tests", "commerce-" + suffix);
        var product = new Product(Guid.NewGuid(), category.Id, "Test product", "product-" + suffix, "Transaction scenario");
        db.AddRange(category, product);
        var variants = new List<Guid>(); var stocks = new List<Guid>();
        for (var i = 0; i < lines; i++)
        {
            var variant = new ProductVariant(Guid.NewGuid(), product.Id, suffix + "-" + i, "Variant " + i, price);
            var stock = new InventoryItem(Guid.NewGuid(), variant.Id, available, clock.GetUtcNow());
            db.AddRange(variant, stock); variants.Add(variant.Id); stocks.Add(stock.Id);
        }
        await db.SaveChangesAsync();
        return new(Guid.NewGuid(), variants.ToArray(), stocks.ToArray(), clock, new SqlCommerce(fixture, clock));
    }
    private static async Task<CartDto> Fill(Scenario s, Guid? customer = null, int quantity = 1)
    {
        var owner = customer ?? s.Customer;
        var cart = await s.Commerce.CartAsync(owner);
        foreach (var variant in s.Variants)
            cart = await s.Commerce.SetItemAsync(owner, variant, new(quantity, cart.Version));
        return cart;
    }
    private static async Task<CheckoutDto> Checkout(Scenario s, Guid? customer = null, int quantity = 1) =>
        await s.Commerce.CheckoutAsync(customer ?? s.Customer, Request(await Fill(s, customer, quantity)), "test-checkout");

    private async Task Ledger(Scenario s, int available, int reserved, int sold)
    {
        await using var db = fixture.CreateDbContext();
        foreach (var id in s.Stocks)
        {
            var stock = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == id);
            Assert.Equal((available, reserved, sold), (stock.Available, stock.Reserved, stock.Sold));
            Assert.Equal((long)stock.Available, stock.Movements.Sum(x => (long)x.AvailableDelta));
            Assert.Equal((long)stock.Reserved, stock.Movements.Sum(x => (long)x.ReservedDelta));
            Assert.Equal((long)stock.Sold, stock.Movements.Sum(x => (long)x.SoldDelta));
        }
    }
    // Tasks start together and use independent contexts/connections, without sleeps.
    private static async Task<Exception?[]> Race(Func<Task> first, Func<Task> second)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Exception?> Run(Func<Task> action)
        {
            await start.Task;
            return await Record.ExceptionAsync(action);
        }
        var a = Run(first); var b = Run(second); start.SetResult();
        return await Task.WhenAll(a, b);
    }

    [Fact]
    public async Task Cart_persists_merges_edits_removes_and_expires_without_reserving_stock()
    {
        var s = await Create(lines: 2);
        var cart = await Fill(s); var original = cart.Version;
        cart = await s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(3, cart.Version));
        Assert.NotEqual(original, cart.Version); Assert.Equal(2, cart.Items.Count);
        Assert.Equal(3, cart.Items.Single(x => x.VariantId == s.Variants[0]).Quantity);
        var fresh = new SqlCommerce(fixture, s.Clock);
        Assert.Equal(cart.Version, (await fresh.CartAsync(s.Customer)).Version);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(2, original)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(0, cart.Version)));
        cart = await s.Commerce.RemoveItemAsync(s.Customer, s.Variants[0], new(cart.Version));
        Assert.Single(cart.Items);
        cart = await s.Commerce.RemoveItemAsync(s.Customer, null, new(cart.Version)); Assert.Empty(cart.Items);
        cart = await Fill(s); s.Clock.Advance(TimeSpan.FromDays(30));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer, Request(cart), "expired"));
        Assert.Empty((await fresh.CartAsync(s.Customer)).Items);
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Concurrent_cart_creation_and_stale_edits_preserve_one_cart()
    {
        var s = await Create();
        var carts = await Task.WhenAll(s.Commerce.CartAsync(s.Customer), s.Commerce.CartAsync(s.Customer));
        Assert.Equal(carts[0].Id, carts[1].Id);
        var errors = await Race(
            async () => await s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(1, carts[0].Version)),
            async () => await s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(2, carts[1].Version)));
        Assert.Single(errors.Where(x => x is null));
        Assert.IsType<ResourceConflictException>(Assert.Single(errors.Where(x => x is not null)));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Carts.CountAsync(x => x.CustomerId == s.Customer));
        Assert.Single((await s.Commerce.CartAsync(s.Customer)).Items);
    }

    [Fact]
    public async Task Checkout_is_atomic_replayable_and_preserves_price_address_and_history_snapshots()
    {
        var s = await Create(lines: 2); var request = Request(await Fill(s, quantity: 2));
        var created = await s.Commerce.CheckoutAsync(s.Customer, request, "snapshot");
        Assert.Equal(created, await s.Commerce.CheckoutAsync(s.Customer, request, "replay"));
        Assert.Equal(493.80m, created.Total); Assert.Empty((await s.Commerce.CartAsync(s.Customer)).Items);
        await using (var db = fixture.CreateDbContext())
        {
            foreach (var variant in await db.Variants.Where(x => s.Variants.Contains(x.Id)).ToListAsync())
            { variant.ChangePrice(999m); variant.Delete(); }
            await db.SaveChangesAsync();
            Assert.Equal(1, await db.Orders.CountAsync(x => x.CustomerId == s.Customer));
            Assert.Equal(1, await db.CommerceOperations.CountAsync(x => x.CustomerId == s.Customer));
        }
        var order = await s.Commerce.OrderAsync(s.Customer, created.OrderId);
        Assert.Equal(493.80m, order.Total); Assert.Equal(Address, order.Shipping);
        Assert.All(order.Items, x => Assert.Equal(123.45m, x.UnitPrice));
        Assert.Equal(new[] { "Pending", "InventoryReserved", "PaymentPending" }, order.History.Select(x => x.To));
        await Ledger(s, 3, 2, 0);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Changed_price_or_retired_offer_rejects_stale_checkout_without_side_effects(bool retire)
    {
        var s = await Create(); var cart = await Fill(s);
        await using (var db = fixture.CreateDbContext())
        {
            var variant = await db.Variants.SingleAsync(x => x.Id == s.Variants[0]);
            if (retire) variant.Delete(); else variant.ChangePrice(999m);
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer, Request(cart), "changed"));
        Assert.Single((await s.Commerce.CartAsync(s.Customer)).Items);
        await using var read = fixture.CreateDbContext();
        Assert.False(await read.Orders.AnyAsync(x => x.CustomerId == s.Customer));
        Assert.False(await read.CommerceOperations.AnyAsync(x => x.CustomerId == s.Customer));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Insufficient_multi_line_checkout_rolls_back_and_same_key_can_retry_after_restock()
    {
        var s = await Create(available: 1, lines: 2); var cart = await Fill(s);
        var other = Guid.NewGuid(); var otherCart = await s.Commerce.CartAsync(other);
        otherCart = await s.Commerce.SetItemAsync(other, s.Variants[1], new(1, otherCart.Version));
        await s.Commerce.CheckoutAsync(other, Request(otherCart), "competing");
        var request = Request(cart);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer, request, "insufficient"));
        await using (var db = fixture.CreateDbContext())
        {
            Assert.False(await db.Orders.AnyAsync(x => x.CustomerId == s.Customer));
            Assert.False(await db.CommerceOperations.AnyAsync(x => x.CustomerId == s.Customer));
            var first = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == s.Stocks[0]);
            Assert.Equal((1, 0, 0), (first.Available, first.Reserved, first.Sold)); Assert.Single(first.Movements);
            var second = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == s.Stocks[1]);
            second.Receive(1, "Test restock", Guid.NewGuid(), s.Clock.GetUtcNow()); await db.SaveChangesAsync();
        }
        Assert.Equal(2, (await s.Commerce.CartAsync(s.Customer)).Items.Count);
        Assert.Equal("PaymentPending", (await s.Commerce.CheckoutAsync(s.Customer, request, "retry")).Status);
    }

    [Fact]
    public async Task Concurrent_checkout_of_last_unit_has_one_winner_and_no_overselling()
    {
        var s = await Create(available: 1); var other = Guid.NewGuid();
        var a = Request(await Fill(s)); var b = Request(await Fill(s, other));
        var errors = await Race(async () => await s.Commerce.CheckoutAsync(s.Customer, a, "race-a"),
            async () => await s.Commerce.CheckoutAsync(other, b, "race-b"));
        Assert.Single(errors.Where(x => x is null));
        Assert.IsType<ResourceConflictException>(Assert.Single(errors.Where(x => x is not null)));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Reservations.CountAsync(x => x.InventoryItemId == s.Stocks[0]));
        Assert.Equal(1, await db.Orders.CountAsync(x => x.CustomerId == s.Customer || x.CustomerId == other));
        Assert.Equal(1, (await s.Commerce.CartAsync(s.Customer)).Items.Count + (await s.Commerce.CartAsync(other)).Items.Count);
        await Ledger(s, 0, 1, 0);
    }

    [Fact]
    public async Task Concurrent_identical_checkout_replays_one_committed_order()
    {
        var s = await Create(); var request = Request(await Fill(s));
        var results = await Task.WhenAll(s.Commerce.CheckoutAsync(s.Customer, request, "a"), s.Commerce.CheckoutAsync(s.Customer, request, "b"));
        Assert.Equal(results[0], results[1]);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer,
            request with { Shipping = Address with { City = "Mumbai" } }, "changed-payload"));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Orders.CountAsync(x => x.CustomerId == s.Customer));
        await Ledger(s, 4, 1, 0);
    }

    [Fact]
    public async Task Successful_payment_replays_concurrently_without_duplicate_charge_or_capture()
    {
        var s = await Create(lines: 2); var order = await Checkout(s, quantity: 2);
        var request = new PaymentRequest(Key(), SimulatedPaymentOutcome.Success);
        var results = await Task.WhenAll(s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "a"),
            s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "b"));
        Assert.Equal(results[0], results[1]); Assert.Equal("Succeeded", results[0].State);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.PayAsync(s.Customer, order.OrderId,
            request with { Outcome = SimulatedPaymentOutcome.Failure }, false, "changed"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.PayAsync(s.Customer, order.OrderId,
            request with { IdempotencyKey = Key() }, false, "new-key"));
        var otherOrder = await Checkout(s);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.PayAsync(s.Customer, otherOrder.OrderId, request, false, "wrong-order"));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Payments.CountAsync(x => x.OrderId == order.OrderId));
        Assert.Equal(2, await db.Movements.CountAsync(x => x.OrderId == order.OrderId && x.Kind == InventoryMovementKind.Captured));
        await Ledger(s, 2, 1, 2);
    }

    [Fact]
    public async Task Different_concurrent_payment_keys_still_create_only_one_payment()
    {
        var s = await Create(); var order = await Checkout(s);
        var errors = await Race(async () => await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "a"),
            async () => await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "b"));
        Assert.Single(errors.Where(x => x is null));
        Assert.IsType<ResourceConflictException>(Assert.Single(errors.Where(x => x is not null)));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Payments.CountAsync(x => x.OrderId == order.OrderId));
        await Ledger(s, 4, 0, 1);
    }

    [Fact]
    public async Task Failed_payment_releases_every_line_once_and_cannot_be_refunded()
    {
        var s = await Create(lines: 2); var order = await Checkout(s, quantity: 2);
        var request = new PaymentRequest(Key(), SimulatedPaymentOutcome.Failure);
        var failed = await s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "failure");
        Assert.Equal("Failed", failed.State); Assert.Equal("Failed", failed.OrderStatus);
        Assert.Equal(failed, await s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "replay"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Refund"), true, "invalid"));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(2, await db.Movements.CountAsync(x => x.OrderId == order.OrderId && x.Kind == InventoryMovementKind.Released));
        Assert.False(await db.Refunds.AnyAsync(x => x.OrderId == order.OrderId));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Pending_payment_settlement_is_idempotent_and_original_response_remains_frozen()
    {
        var s = await Create(); var order = await Checkout(s);
        var request = new PaymentRequest(Key(), SimulatedPaymentOutcome.Pending);
        var pending = await s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "pending");
        Assert.Equal("Pending", pending.State); await Ledger(s, 4, 1, 0);
        await Assert.ThrowsAsync<ArgumentException>(() => s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Pending), true, "invalid"));
        var settlement = new PaymentRequest(Key(), SimulatedPaymentOutcome.Success);
        var settled = await s.Commerce.PayAsync(s.Customer, order.OrderId, settlement, true, "settle");
        Assert.Equal(pending.Id, settled.Id);
        Assert.Equal(settled, await s.Commerce.PayAsync(s.Customer, order.OrderId, settlement, true, "replay-settle"));
        Assert.Equal(pending, await s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "replay-pending"));
        Assert.Equal("Confirmed", (await s.Commerce.OrderAsync(s.Customer, order.OrderId)).Status);
        await Ledger(s, 4, 0, 1);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Reservation_expiry_at_exact_deadline_restores_inventory_and_fails_pending_payment(bool worker)
    {
        var s = await Create(lines: 2); var order = await Checkout(s);
        await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Pending), false, "pending");
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        if (worker)
        {
            Assert.True(await s.Commerce.ExpireAsync(100) >= 1);
            Assert.Equal(0, await s.Commerce.ExpireAsync(100));
        }
        else Assert.Equal("Failed", (await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), true, "late")).State);
        var current = await s.Commerce.OrderAsync(s.Customer, order.OrderId);
        Assert.Equal("Failed", current.Status); Assert.Equal("Failed", current.Payment!.State);
        await using var db = fixture.CreateDbContext();
        Assert.All(await db.Reservations.Where(x => x.OrderId == order.OrderId).ToListAsync(), r => Assert.Equal(ReservationStatus.Expired, r.Status));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Expiry_racing_payment_never_captures_expired_reservations()
    {
        var s = await Create(); var order = await Checkout(s); s.Clock.Advance(TimeSpan.FromMinutes(10));
        var errors = await Race(async () => await s.Commerce.ExpireAsync(100),
            async () => await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "late-race"));
        Assert.All(errors.Where(x => x is not null), e => Assert.IsType<ResourceConflictException>(e));
        Assert.Equal("Failed", (await s.Commerce.OrderAsync(s.Customer, order.OrderId)).Status);
        await Ledger(s, 5, 0, 0);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Unpaid_cancellation_restores_stock_and_replays_without_double_release(bool pendingPayment)
    {
        var s = await Create(); var order = await Checkout(s);
        if (pendingPayment) await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Pending), false, "pending");
        var request = new OrderActionRequest(Key(), "Changed plans");
        var cancelled = await s.Commerce.CancelAsync(s.Customer, order.OrderId, request, false, "cancel");
        Assert.Equal("Cancelled", cancelled.Status); Assert.Null(cancelled.RefundId);
        Assert.Equal(cancelled, await s.Commerce.CancelAsync(s.Customer, order.OrderId, request, false, "replay"));
        var read = await s.Commerce.OrderAsync(s.Customer, order.OrderId);
        if (pendingPayment) Assert.Equal("Failed", read.Payment!.State); else Assert.Null(read.Payment);
        await Ledger(s, 5, 0, 0);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Captured_pre_fulfillment_cancellation_or_refund_returns_full_amount_and_stock_once(bool refund)
    {
        var s = await Create(lines: 2); var order = await Checkout(s, quantity: 2);
        await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "paid");
        var request = new OrderActionRequest(Key(), "Cancel before fulfillment");
        var returned = await s.Commerce.CancelAsync(s.Customer, order.OrderId, request, refund, "return");
        Assert.Equal("Refunded", returned.Status); Assert.Equal(order.Total, returned.RefundedAmount);
        Assert.NotNull(returned.RefundId);
        Assert.Equal(returned, await s.Commerce.CancelAsync(s.Customer, order.OrderId, request, refund, "replay"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CancelAsync(s.Customer, order.OrderId, request with { IdempotencyKey = Key() }, refund, "duplicate"));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Refunds.CountAsync(x => x.OrderId == order.OrderId));
        Assert.Equal(2, await db.Movements.CountAsync(x => x.OrderId == order.OrderId && x.Kind == InventoryMovementKind.Returned));
        Assert.All(await db.Reservations.Where(x => x.OrderId == order.OrderId).ToListAsync(), r => Assert.Equal(ReservationStatus.Returned, r.Status));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Concurrent_refunds_with_different_keys_do_not_over_refund_or_restock_twice()
    {
        var s = await Create(); var order = await Checkout(s);
        await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "paid");
        var errors = await Race(async () => await s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Return a"), true, "a"),
            async () => await s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Return b"), true, "b"));
        Assert.Single(errors.Where(x => x is null));
        Assert.IsType<ResourceConflictException>(Assert.Single(errors.Where(x => x is not null)));
        await Ledger(s, 5, 0, 0);
        await using var db = fixture.CreateDbContext();
        Assert.Equal(order.Total, await db.Refunds.Where(x => x.OrderId == order.OrderId).SumAsync(x => x.Amount));
    }

    [Fact]
    public async Task Payment_racing_cancellation_finishes_cancelled_or_refunded_with_all_stock_restored()
    {
        var s = await Create(); var order = await Checkout(s);
        var errors = await Race(async () => await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "pay"),
            async () => await s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Cancel race"), false, "cancel"));
        Assert.All(errors.Where(x => x is not null), e => Assert.IsType<ResourceConflictException>(e));
        var current = await s.Commerce.OrderAsync(s.Customer, order.OrderId);
        Assert.Contains(current.Status, new[] { "Cancelled", "Refunded" });
        if (current.Status == "Refunded") Assert.Equal(order.Total, current.Refund!.Amount);
        else Assert.Null(current.Payment);
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Fulfillment_enforces_transitions_and_rejects_refunds_without_physical_return_evidence()
    {
        var s = await Create(); var order = await Checkout(s); var admin = Guid.NewGuid();
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.FulfillAsync(admin, order.OrderId, FulfillmentAction.Process, "unpaid"));
        await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "paid");
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.FulfillAsync(admin, order.OrderId, FulfillmentAction.Ship, "skip"));
        foreach (var action in new[] { FulfillmentAction.Process, FulfillmentAction.Ship, FulfillmentAction.Deliver })
        {
            await s.Commerce.FulfillAsync(admin, order.OrderId, action, "fulfill");
            await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Too late"), true, "refund"));
            await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Too late"), false, "cancel"));
        }
        var current = await s.Commerce.OrderAsync(s.Customer, order.OrderId);
        Assert.Equal("Delivered", current.Status);
        Assert.Equal(new[] { "Pending", "InventoryReserved", "PaymentPending", "Confirmed", "Processing", "Shipped", "Delivered" }, current.History.Select(x => x.To));
        await Ledger(s, 4, 0, 1);
    }

    [Fact]
    public async Task Ownership_filters_details_history_payment_and_cancellation()
    {
        var s = await Create(); var order = await Checkout(s); var other = Guid.NewGuid();
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => s.Commerce.OrderAsync(other, order.OrderId));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => s.Commerce.PayAsync(other, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "other"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => s.Commerce.CancelAsync(other, order.OrderId, new(Key(), "Stolen"), false, "other"));
        Assert.Empty((await s.Commerce.OrdersAsync(other, 1, 10)).Items);
        var own = await s.Commerce.OrdersAsync(s.Customer, 1, 10);
        Assert.Equal(1, own.TotalCount); Assert.Equal(order.OrderId, Assert.Single(own.Items).Id);
    }

    [Fact]
    public async Task Receipt_database_failure_rolls_back_checkout_cart_stock_order_and_ledger_then_retry_recovers()
    {
        var s = await Create(); var cart = await Fill(s); var request = Request(cart);
        await using var db = fixture.CreateDbContext();
        // Fault is scoped to this generated test database; cleanup is in finally.
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER [reliability].[Phase4TestReceiptFailure] ON [reliability].[CommerceOperations] AFTER INSERT AS BEGIN THROW 51001, 'Injected receipt failure', 1; END");
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => s.Commerce.CheckoutAsync(s.Customer, request, "fault"));
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [reliability].[Phase4TestReceiptFailure]"); }
        Assert.False(await db.Orders.AnyAsync(x => x.CustomerId == s.Customer));
        Assert.False(await db.CommerceOperations.AnyAsync(x => x.CustomerId == s.Customer));
        Assert.Equal(cart.Version, (await s.Commerce.CartAsync(s.Customer)).Version);
        await Ledger(s, 5, 0, 0);
        Assert.Equal("PaymentPending", (await s.Commerce.CheckoutAsync(s.Customer, request, "recovered")).Status);
        await Ledger(s, 4, 1, 0);
    }

    [Fact]
    public async Task Zero_total_checkout_payment_and_refund_remain_valid_auditable_operations()
    {
        var s = await Create(price: 0m); var order = await Checkout(s);
        Assert.Equal(0m, order.Total);
        Assert.Equal("Succeeded", (await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Success), false, "free")).State);
        var refund = await s.Commerce.CancelAsync(s.Customer, order.OrderId, new(Key(), "Cancel free order"), true, "return");
        Assert.NotNull(refund.RefundId); Assert.Equal(0m, refund.RefundedAmount);
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Empty_stale_or_invalid_checkout_and_unavailable_cart_quantity_create_no_order()
    {
        var s = await Create();
        var empty = await s.Commerce.CartAsync(s.Customer);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer, Request(empty), "empty"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.SetItemAsync(s.Customer, s.Variants[0], new(6, empty.Version)));
        var cart = await Fill(s);
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer,
            Request(cart) with { CartVersion = empty.Version }, "stale"));
        await Assert.ThrowsAsync<ArgumentException>(() => s.Commerce.CheckoutAsync(s.Customer,
            Request(cart) with { IdempotencyKey = "invalid key" }, "key"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.CheckoutAsync(s.Customer,
            Request(cart) with { Quote = new string('0', 64) }, "forged"));
        await using var db = fixture.CreateDbContext();
        Assert.False(await db.Orders.AnyAsync(x => x.CustomerId == s.Customer));
        Assert.False(await db.CommerceOperations.AnyAsync(x => x.CustomerId == s.Customer));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Failed_pending_payment_settlement_releases_stock_and_rejects_later_success()
    {
        var s = await Create(); var order = await Checkout(s);
        await s.Commerce.PayAsync(s.Customer, order.OrderId, new(Key(), SimulatedPaymentOutcome.Pending), false, "pending");
        var decline = new PaymentRequest(Key(), SimulatedPaymentOutcome.Failure);
        var failed = await s.Commerce.PayAsync(s.Customer, order.OrderId, decline, true, "decline");
        Assert.Equal("Failed", failed.State);
        Assert.Equal(failed, await s.Commerce.PayAsync(s.Customer, order.OrderId, decline, true, "replay"));
        await Assert.ThrowsAsync<ResourceConflictException>(() => s.Commerce.PayAsync(s.Customer, order.OrderId,
            new(Key(), SimulatedPaymentOutcome.Success), true, "late"));
        await Ledger(s, 5, 0, 0);
    }

    [Fact]
    public async Task Receipt_failure_during_payment_rolls_back_capture_and_retry_succeeds()
    {
        var s = await Create(); var order = await Checkout(s);
        var request = new PaymentRequest(Key(), SimulatedPaymentOutcome.Success);
        await using var db = fixture.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER [reliability].[Phase4TestPaymentFailure] ON [reliability].[CommerceOperations] AFTER INSERT AS BEGIN THROW 51001, 'Injected payment receipt failure', 1; END");
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "fault"));
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [reliability].[Phase4TestPaymentFailure]"); }
        Assert.Equal("PaymentPending", (await s.Commerce.OrderAsync(s.Customer, order.OrderId)).Status);
        Assert.False(await db.Payments.AnyAsync(x => x.OrderId == order.OrderId));
        await Ledger(s, 4, 1, 0);
        Assert.Equal("Succeeded", (await s.Commerce.PayAsync(s.Customer, order.OrderId, request, false, "retry")).State);
        await Ledger(s, 4, 0, 1);
    }

    [Fact]
    public async Task Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger()
    {
        var database = "CommerceFlowUpgradeTests_" + Guid.NewGuid().ToString("N");
        var connection = TestSqlEndpoint.ForDatabase(database, connectTimeout: 15);
        var options = new DbContextOptionsBuilder<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>()
            .UseSqlServer(connection.ConnectionString).Options;
        await using var db = new CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext(options);
        try
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            await migrator.MigrateAsync("20261125113158_Phase3Completion");
            var now = DateTimeOffset.UtcNow; var key = Key();
            var category = new Category(Guid.NewGuid(), "Existing", "existing-" + key);
            var product = new Product(Guid.NewGuid(), category.Id, "Existing", "existing-product-" + key, "Upgrade");
            var variant = new ProductVariant(Guid.NewGuid(), product.Id, key, "Existing", 123.45m);
            var stock = new InventoryItem(Guid.NewGuid(), variant.Id, 2, now);
            var order = new CommerceFlow.Domain.Ordering.Order(Guid.NewGuid(), Guid.NewGuid(),
                [CommerceFlow.Domain.Ordering.OrderItem.Snapshot(variant, 1)], now,
                new CommerceFlow.Domain.Ordering.ShippingAddress("Existing", "12 Road", null, "Pune", "MH", "411001", "IN"));
            var reservation = stock.Reserve(Guid.NewGuid(), order.Id, 1, now, TimeSpan.FromMinutes(10));
            // Represent historical writes, before the Phase 9 save hook/table existed.
            // Use the same relational mappings but base EF persistence, not current runtime hooks.
            await using(var legacyWriter=new DbContext(new DbContextOptionsBuilder()
                .UseSqlServer(connection.ConnectionString).UseModel(db.Model).Options))
            {
                legacyWriter.AddRange(category, product, variant, stock, order, reservation);
                await legacyWriter.SaveChangesAsync();
            }
            db.ChangeTracker.Clear();
            await migrator.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(123.45m, (await db.Orders.Include(x => x.Items).SingleAsync(x => x.Id == order.Id)).Total);
            var stored = await db.InventoryItems.Include(x => x.Movements).SingleAsync(x => x.Id == stock.Id);
            Assert.Equal((1, 1, 0), (stored.Available, stored.Reserved, stored.Sold));
            Assert.Equal(2, stored.Movements.Count);
            Assert.Equal(ReservationStatus.Active, (await db.Reservations.SingleAsync(x => x.Id == reservation.Id)).Status);
            Assert.False(await db.Carts.AnyAsync()); Assert.False(await db.Payments.AnyAsync());
            // The additive seed is installed only on upgrade, and current writes then invalidate normally.
            var revision=await db.Set<CommerceFlow.Infrastructure.Caching.CacheRevision>().SingleAsync();
            Assert.Equal(0,revision.Generation);
            var currentVariant=await db.Variants.SingleAsync(x=>x.Id==variant.Id);currentVariant.ChangePrice(124m);
            await db.SaveChangesAsync();
            await db.Entry(revision).ReloadAsync();Assert.Equal(1,revision.Generation);
            Assert.Equal(123.45m,(await db.Orders.SingleAsync(x=>x.Id==order.Id)).Total);
        }
        finally
        {
            if (new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog != database ||
                !database.StartsWith("CommerceFlowUpgradeTests_", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing cleanup outside generated upgrade database.");
            TestSqlEndpoint.AssertCleanup(db.Database.GetConnectionString()!);
            await db.Database.EnsureDeletedAsync();
        }
    }

}
