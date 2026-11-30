using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Messaging;
using CommerceFlow.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed class DistributedParticipantSqlTests : IAsyncLifetime
{
    private readonly DistributedSqlFixture _sql = new();
    public Task InitializeAsync() => _sql.InitializeAsync();
    public Task DisposeAsync() => _sql.DisposeAsync();
    private ReliableConsumer<InventoryDbContext> Stock() => new(_sql.Inventory, new InventoryConsumer(_sql.Clock), _sql.Clock, NullLogger<ReliableConsumer<InventoryDbContext>>.Instance);
    private ReliableConsumer<PaymentsDbContext> Money() => new(_sql.Payments, new PaymentConsumer(_sql.Clock), _sql.Clock, NullLogger<ReliableConsumer<PaymentsDbContext>>.Instance);
    private CommerceMessage Request(WorkKind kind, Guid? order = null, Guid? customer = null, Guid? variant = null) => new(Guid.NewGuid(), order ?? Guid.NewGuid(), customer ?? Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ordering", kind, 25, "INR", [new(variant ?? Guid.NewGuid(), 1)], "Success", _sql.Clock.GetUtcNow(), _sql.Clock.GetUtcNow().AddMinutes(10));
    private async Task Provision(Guid variant, int initial)
    {
        var m = Request(WorkKind.ProvisionInventory, Guid.Empty, Guid.Empty, variant) with { InitialStock = initial, InitiatorId = Guid.NewGuid() }; await Stock().AcceptAsync(m, 0);
    }
    private async Task AssertLedger(Guid variant, int available, int reserved, int sold)
    {
        await using var db = _sql.Inventory.CreateDbContext(); var stock = await db.Stock.Include(x => x.Movements).SingleAsync(x => x.VariantId == variant);
        Assert.Equal(available, stock.Available); Assert.Equal(reserved, stock.Reserved); Assert.Equal(sold, stock.Sold);
        Assert.Equal(stock.Available, stock.Movements.Sum(x => x.AvailableDelta)); Assert.Equal(stock.Reserved, stock.Movements.Sum(x => x.ReservedDelta)); Assert.Equal(stock.Sold, stock.Movements.Sum(x => x.SoldDelta));
    }
    [Fact]
    public async Task Concurrent_last_unit_reservations_allow_one_winner_and_preserve_the_ledger()
    {
        var variant = Guid.NewGuid(); await Provision(variant, 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var count = 0;
        var inner = new InventoryConsumer(_sql.Clock);
        var barrier = new BarrierConsumer<InventoryDbContext>(inner, async ct => { if (Interlocked.Increment(ref count) == 2) entered.TrySetResult(); await entered.Task.WaitAsync(ct); });
        var consumer = new ReliableConsumer<InventoryDbContext>(_sql.Inventory, barrier, _sql.Clock, NullLogger<ReliableConsumer<InventoryDbContext>>.Instance);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await Task.WhenAll(consumer.AcceptAsync(Request(WorkKind.ReserveInventory, variant: variant), 0, deadline.Token), consumer.AcceptAsync(Request(WorkKind.ReserveInventory, variant: variant), 0, deadline.Token));
        await using var db = _sql.Inventory.CreateDbContext(); Assert.Equal(1, await db.Reservations.CountAsync(x => x.Status == ReservationStatus.Active));
        Assert.Equal(1, await db.Fences.CountAsync(x => x.State == "Rejected")); await AssertLedger(variant, 0, 1, 0);
    }
    [Fact]
    public async Task Duplicate_capture_and_refund_under_new_message_ids_produce_one_financial_effect_each()
    {
        var authorization = Request(WorkKind.AuthorizePayment); await Money().AcceptAsync(authorization, 0);
        var capture = authorization with { MessageId = Guid.NewGuid(), Kind = WorkKind.CapturePayment }; await Task.WhenAll(Money().AcceptAsync(capture, 0), Money().AcceptAsync(capture with { MessageId = Guid.NewGuid() }, 0));
        var refund = authorization with { MessageId = Guid.NewGuid(), OperationId = Guid.NewGuid(), Kind = WorkKind.CancelOrRefundPayment }; await Task.WhenAll(Money().AcceptAsync(refund, 0), Money().AcceptAsync(refund with { MessageId = Guid.NewGuid() }, 0));
        await using var db = _sql.Payments.CreateDbContext(); Assert.Single(await db.Payments.ToListAsync()); Assert.Single(await db.Refunds.ToListAsync());
        Assert.Equal(25, await db.Payments.SumAsync(x => x.Amount)); Assert.Equal(25, await db.Refunds.SumAsync(x => x.Amount));
        Assert.Equal("Refunded", (await db.Processes.SingleAsync()).State);
    }
    [Fact]
    public async Task Cancellation_fences_block_resurrection_by_late_reserve_authorize_and_capture()
    {
        var variant = Guid.NewGuid(); await Provision(variant, 1); var original = Request(WorkKind.ReserveInventory, variant: variant);
        await Stock().AcceptAsync(original with { MessageId = Guid.NewGuid(), Kind = WorkKind.CancelInventory }, 0); await Stock().AcceptAsync(original, 0);
        await AssertLedger(variant, 1, 0, 0);
        var payment = original with { Kind = WorkKind.AuthorizePayment, MessageId = Guid.NewGuid() }; await Money().AcceptAsync(payment with { Kind = WorkKind.CancelOrRefundPayment, MessageId = Guid.NewGuid() }, 0);
        await Money().AcceptAsync(payment, 0); await Money().AcceptAsync(payment with { Kind = WorkKind.CapturePayment, MessageId = Guid.NewGuid() }, 0);
        await using var db = _sql.Payments.CreateDbContext(); Assert.Empty(await db.Payments.ToListAsync()); Assert.Empty(await db.Refunds.ToListAsync()); Assert.Equal("Cancelled", (await db.Processes.SingleAsync()).State);
    }
    [Fact]
    public async Task Ownership_and_amount_conflicts_are_quarantined_without_mutating_the_original_payment()
    {
        var original = Request(WorkKind.AuthorizePayment); await Money().AcceptAsync(original, 0);
        var attack = original with { MessageId = Guid.NewGuid(), Kind = WorkKind.CapturePayment, CustomerId = Guid.NewGuid(), Amount = 26 }; await Money().AcceptAsync(attack, 0);
        await using var db = _sql.Payments.CreateDbContext(); Assert.Empty(await db.Payments.ToListAsync());
        Assert.Equal(original.CustomerId, (await db.Processes.SingleAsync()).CustomerId); Assert.Equal(25, (await db.Processes.SingleAsync()).Amount);
        Assert.Equal("Quarantined", (await db.Set<IncomingMessage>().SingleAsync(x => x.Id == attack.MessageId)).State);
    }
    [Fact]
    public async Task Receipt_write_failure_rolls_back_stock_and_outbox_then_same_operation_recovers()
    {
        var variant = Guid.NewGuid(); await Provision(variant, 1); var reserve = Request(WorkKind.ReserveInventory, variant: variant);
        await using (var setup = _sql.Inventory.CreateDbContext()) await setup.Database.ExecuteSqlRawAsync("CREATE TRIGGER [messaging].[FailReceipt] ON [messaging].[BusinessReceipts] AFTER INSERT AS THROW 51001,'Fixture rollback',1;");
        try
        {
            await Stock().AcceptAsync(reserve, 0); await AssertLedger(variant, 1, 0, 0);
            await using var db = _sql.Inventory.CreateDbContext(); Assert.Empty(await db.Reservations.ToListAsync()); Assert.Empty(await db.Fences.ToListAsync());
            Assert.Equal("Retry", (await db.Set<IncomingMessage>().SingleAsync(x => x.Id == reserve.MessageId)).State);
            Assert.DoesNotContain(await db.Set<OutgoingMessage>().ToListAsync(), x => x.Id == reserve.Reply(WorkKind.InventoryReserved).MessageId);
        }
        finally { await using var cleanup = _sql.Inventory.CreateDbContext(); await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER [messaging].[FailReceipt]"); }
        _sql.Clock.Advance(TimeSpan.FromSeconds(1)); await Stock().AcceptAsync(reserve, 1); await AssertLedger(variant, 0, 1, 0);
    }
    [Fact]
    public async Task Expiry_is_authoritative_and_late_stock_commit_cannot_sell_expired_units()
    {
        var variant = Guid.NewGuid(); await Provision(variant, 1); var reserve = Request(WorkKind.ReserveInventory, variant: variant); await Stock().AcceptAsync(reserve, 0);
        _sql.Clock.Advance(TimeSpan.FromMinutes(10)); Assert.Equal(1, await InventoryConsumer.ExpireAsync(_sql.Inventory, _sql.Clock));
        await Stock().AcceptAsync(reserve with { MessageId = Guid.NewGuid(), Kind = WorkKind.CommitInventory }, 0); await AssertLedger(variant, 1, 0, 0);
        await using var db = _sql.Inventory.CreateDbContext(); Assert.Equal(ReservationStatus.Expired, (await db.Reservations.SingleAsync()).Status);
    }
    [Fact]
    public async Task Administrative_adjustment_uses_real_stock_version_and_cannot_remove_reserved_units()
    {
        var variant = Guid.NewGuid(); await Provision(variant, 1); var management = new InventoryManagement(_sql.Inventory, _sql.Clock); var old = (await management.FindAsync(variant))!;
        await Stock().AcceptAsync(Request(WorkKind.ReserveInventory, variant: variant), 0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => management.AdjustAsync(variant, new(Guid.NewGuid(), Guid.NewGuid(), -1, "Race with reservation", old.Version)));
        var current = (await management.FindAsync(variant))!;
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => management.AdjustAsync(variant, new(Guid.NewGuid(), Guid.NewGuid(), -1, "Cannot remove reserved unit", current.Version)));
        await AssertLedger(variant, 0, 1, 0);
    }
    [Fact]
    public async Task Multi_line_reservation_rejects_the_whole_order_when_one_line_has_no_stock()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); await Provision(first, 1); await Provision(second, 0);
        var command = Request(WorkKind.ReserveInventory, variant: first) with { Lines = [new(first, 1), new(second, 1)] }; await Stock().AcceptAsync(command, 0);
        await AssertLedger(first, 1, 0, 0); await AssertLedger(second, 0, 0, 0);
        await using var db = _sql.Inventory.CreateDbContext(); Assert.Empty(await db.Reservations.ToListAsync()); Assert.Equal("Rejected", (await db.Fences.SingleAsync()).State);
    }
    [Fact]
    public async Task Capture_and_cancellation_race_leaves_no_net_charge_and_at_most_one_refund()
    {
        var original = Request(WorkKind.AuthorizePayment); await Money().AcceptAsync(original, 0);
        var capture = original with { MessageId = Guid.NewGuid(), Kind = WorkKind.CapturePayment };
        var cancel = original with { MessageId = Guid.NewGuid(), OperationId = Guid.NewGuid(), Kind = WorkKind.CancelOrRefundPayment };
        var barrier = new Barrier(2);
        // Rendezvous before the consumer's transaction lock, not while holding it.
        var tasks = new[] { Task.Run(async () => { Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10))); await Money().AcceptAsync(capture, 0); }), Task.Run(async () => { Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10))); await Money().AcceptAsync(cancel, 0); }) };
        await Task.WhenAll(tasks); barrier.Dispose();
        await using var db = _sql.Payments.CreateDbContext(); var charged = await db.Payments.CountAsync(); Assert.InRange(charged, 0, 1); Assert.Equal(charged, await db.Refunds.CountAsync());
        Assert.Equal(await db.Payments.SumAsync(x => (decimal?)x.Amount) ?? 0, await db.Refunds.SumAsync(x => (decimal?)x.Amount) ?? 0);
        Assert.Contains((await db.Processes.SingleAsync()).State, new[] { "Cancelled", "Refunded" });
    }
    [Fact]
    public async Task Changed_transport_identity_content_is_quarantined_without_destroying_the_completed_inbox()
    {
        var original = Request(WorkKind.AuthorizePayment); await Money().AcceptAsync(original, 0);
        await Money().AcceptAsync(original with { Amount = 26 }, 0);
        await using var db = _sql.Payments.CreateDbContext(); Assert.Equal("Completed", (await db.Set<IncomingMessage>().SingleAsync(x => x.Id == original.MessageId)).State);
        Assert.Single(await db.Set<IncomingMessage>().Where(x => x.State == "Quarantined" && x.ErrorCode == "conflicting_message_identity" && x.Body == "").ToListAsync());
        Assert.Empty(await db.Payments.ToListAsync()); Assert.Equal(25, (await db.Processes.SingleAsync()).Amount);
    }
    [Fact]
    public async Task One_expiration_rollback_does_not_prevent_another_orders_stock_release()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); await Provision(first, 1); await Provision(second, 1);
        var bad = Request(WorkKind.ReserveInventory, variant: first); var good = Request(WorkKind.ReserveInventory, variant: second);
        await Stock().AcceptAsync(bad, 0); await Stock().AcceptAsync(good, 0); _sql.Clock.Advance(TimeSpan.FromMinutes(10));
        await using (var db = _sql.Inventory.CreateDbContext())
        {
            // CREATE TRIGGER persists its body. Bind the setup value as a typed
            // GUID, then embed only its canonical SQL conversion in that body.
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @triggerSql nvarchar(max) = N'
                CREATE TRIGGER [inventory].[FailOneExpiry] ON [inventory].[Movements]
                AFTER INSERT AS BEGIN
                    IF EXISTS(SELECT 1 FROM inserted WHERE [OrderId]=''__OrderId__'')
                        THROW 51001,''Fixture one-order rollback'',1;
                END';
                SET @triggerSql = REPLACE(@triggerSql, N'__OrderId__', CONVERT(nvarchar(36), @orderId));
                EXEC sys.sp_executesql @triggerSql;
                """, new Microsoft.Data.SqlClient.SqlParameter("@orderId", System.Data.SqlDbType.UniqueIdentifier) { Value = bad.OrderId });
        }
        try { Assert.Equal(1, await InventoryConsumer.ExpireAsync(_sql.Inventory, _sql.Clock)); await AssertLedger(first, 0, 1, 0); await AssertLedger(second, 1, 0, 0); }
        finally { await using var db = _sql.Inventory.CreateDbContext(); await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [inventory].[FailOneExpiry]"); }
        Assert.Equal(1, await InventoryConsumer.ExpireAsync(_sql.Inventory, _sql.Clock)); await AssertLedger(first, 1, 0, 0);
    }
    [Fact]
    public async Task Order_acceptance_replays_after_cart_consumption_and_rejects_other_customer_ownership()
    {
        await using (var setup = _sql.Core.CreateDbContext()) await CommerceFlow.Infrastructure.Persistence.DevelopmentCatalogSeeder.SeedAsync(setup, _sql.Clock, distributed: true);
        // Startup must let SQL generate the singleton key and remain idempotent
        // under independent host starts/restarts against the same owned database.
        var guard=new CommerceFlow.Infrastructure.Distributed.DistributedProfileGuard(_sql.Core);
        await Task.WhenAll(guard.StartAsync(CancellationToken.None),guard.StartAsync(CancellationToken.None));
        await guard.StartAsync(CancellationToken.None);
        var customer = Guid.NewGuid(); var commerce = new CommerceFlow.Infrastructure.Distributed.DistributedCommerce(_sql.Core, _sql.Clock);
        var variant = Guid.Parse("30000000-0000-0000-0000-000000000003"); var cart = await commerce.CartAsync(customer);
        cart = await commerce.SetItemAsync(customer, variant, new(1, cart.Version));
        var request = new CommerceFlow.Contracts.Commerce.CheckoutRequest("durable-checkout-replay", cart.Version, cart.Quote, new("Fixture customer", "42 Test Road", null, "Pune", "MH", "411001", "IN"));
        var first = await commerce.CheckoutAsync(customer, request, "ownership-fixture"); var replay = await commerce.CheckoutAsync(customer, request, "ownership-fixture"); Assert.Equal(first, replay);
        await Assert.ThrowsAsync<CommerceFlow.Application.Administration.ResourceNotFoundException>(() => commerce.FindAsync(Guid.NewGuid(), first.OrderId));
        await Assert.ThrowsAsync<CommerceFlow.Application.Administration.ResourceConflictException>(() => commerce.CheckoutAsync(customer, request with { Quote = new string('F', 64) }, "changed-body"));
        await using var db = _sql.Core.CreateDbContext(); Assert.Single(await db.Orders.ToListAsync()); Assert.Empty(await db.InventoryItems.ToListAsync()); Assert.Empty(await db.Payments.ToListAsync());
        Assert.Equal(5999, (await db.Orders.Include(x => x.Items).SingleAsync()).Total);
        Assert.Single(await db.Set<CommerceFlow.Infrastructure.Distributed.DistributedProfileMarker>().ToListAsync());
    }
    [Fact]public async Task Unknown_retry_generation_cannot_create_replayable_payment_authority()
    {
        var original=Request(WorkKind.AuthorizePayment);await Money().AcceptAsync(original,1);
        Guid rejected;
        await using(var db=_sql.Payments.CreateDbContext())
        {
            Assert.Empty(await db.Processes.ToListAsync());var row=await db.Set<IncomingMessage>().SingleAsync();
            Assert.Equal("unknown_retry_generation",row.ErrorCode);Assert.Equal("Quarantined",row.State);Assert.Empty(row.Body);rejected=row.Id;
        }
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Money().ReplayAsync(rejected,Guid.NewGuid(),"An unknown retry cannot be authorized by replay"));
        await Money().AcceptAsync(original,0);
        await using var checkedDb=_sql.Payments.CreateDbContext();Assert.Equal("Authorized",(await checkedDb.Processes.SingleAsync()).State);Assert.Empty(await checkedDb.Payments.ToListAsync());
    }
    private sealed class BarrierConsumer<T>(ICommerceConsumer<T> inner, Func<CancellationToken, Task> barrier) : ICommerceConsumer<T> where T : DbContext
    { public string Name => inner.Name; public async Task ApplyAsync(T db, CommerceMessage message, CancellationToken ct) { await barrier(ct); await inner.ApplyAsync(db, message, ct); } }
}
