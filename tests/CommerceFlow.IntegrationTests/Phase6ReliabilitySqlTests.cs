using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using CommerceFlow.Application.Administration;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Infrastructure.Administration;
using CommerceFlow.Infrastructure.Commerce;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CommerceFlow.IntegrationTests;

[Trait("Category", "SqlServer")]
public sealed partial class Phase6ReliabilitySqlTests : IAsyncLifetime
{
    private readonly SqlServerFixture fixture = new();
    public Task InitializeAsync() => fixture.InitializeAsync();
    public Task DisposeAsync() => fixture.DisposeAsync();
    private sealed class Clock : TimeProvider
    {
        private long _ticks = DateTimeOffset.UtcNow.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void Advance(TimeSpan elapsed) => Interlocked.Add(ref _ticks, elapsed.Ticks);
    }
    private sealed class Errors : ILogger<SqlCommerce>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        { if(level >= LogLevel.Error) Messages.Add(formatter(state,error)); }
    }
    private sealed record Scenario(Guid Customer, Guid Product, Guid[] Variants, Guid[] Stocks, Clock Clock, SqlCommerce Commerce);
    private static string Key() => Guid.NewGuid().ToString("N");
    private static readonly ShippingDto Address = new("Reliability buyer","12 Test Road",null,"Pune","MH","411001","IN");
    private async Task<Scenario> Create(int available=3, int lines=1)
    {
        var clock=new Clock(); var suffix=Key();
        var category=new Category(Guid.NewGuid(),"Reliability","reliable-"+suffix);
        var product=new Product(Guid.NewGuid(),category.Id,"Reliability","reliable-product-"+suffix,"Real SQL scenarios");
        await using var db=fixture.CreateDbContext(); db.AddRange(category,product);
        var variants=new List<Guid>(); var stocks=new List<Guid>();
        for(var i=0;i<lines;i++)
        {
            var v=new ProductVariant(Guid.NewGuid(),product.Id,suffix+"-"+i,"Option "+i,20m);
            var stock=new InventoryItem(Guid.NewGuid(),v.Id,available,clock.GetUtcNow());
            db.AddRange(v,stock); variants.Add(v.Id); stocks.Add(stock.Id);
        }
        await db.SaveChangesAsync();
        return new(Guid.NewGuid(),product.Id,variants.ToArray(),stocks.ToArray(),clock,new(fixture,clock));
    }
    private static async Task<CheckoutRequest> Fill(Scenario s, Guid? owner=null, bool reverse=false)
    {
        var customer=owner ?? s.Customer; var cart=await s.Commerce.CartAsync(customer);
        foreach(var id in reverse?s.Variants.Reverse():s.Variants)
            cart=await s.Commerce.SetItemAsync(customer,id,new(1,cart.Version));
        return new(Key(),cart.Version,cart.Quote,Address);
    }
    private static async Task<CheckoutDto> Order(Scenario s) =>
        await s.Commerce.CheckoutAsync(s.Customer,await Fill(s),"phase6");
    private async Task Ledger(Scenario s)
    {
        await using var db=fixture.CreateDbContext();
        foreach(var id in s.Stocks)
        {
            var stock=await db.InventoryItems.Include(x=>x.Movements).SingleAsync(x=>x.Id==id);
            Assert.True(stock.Available>=0 && stock.Reserved>=0 && stock.Sold>=0);
            Assert.Equal((long)stock.Available,stock.Movements.Sum(x=>(long)x.AvailableDelta));
            Assert.Equal((long)stock.Reserved,stock.Movements.Sum(x=>(long)x.ReservedDelta));
            Assert.Equal((long)stock.Sold,stock.Movements.Sum(x=>(long)x.SoldDelta));
            Assert.Equal(stock.Reserved,await db.Reservations.Where(x=>x.InventoryItemId==id && x.Status==ReservationStatus.Active).SumAsync(x=>x.Quantity));
        }
    }
    private static async Task<Exception?[]> Race(params Func<Task>[] actions)
    {
        var start=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks=actions.Select(async action=>{await start.Task;return await Record.ExceptionAsync(action);}).ToArray();
        start.SetResult(); return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60));
    }
    private static void ExpectedConflict(Exception error)
    {
        Assert.True(error is ResourceConflictException or DbUpdateConcurrencyException ||
            error is SqlException {Number:1205 or 1222 or 51000} ||
            error is DbUpdateException {InnerException:SqlException {Number:1205 or 1222 or 51000}},
            "Unexpected race failure: "+error);
    }

    private sealed class StockBarrier(int participants) : DbCommandInterceptor
    {
        private int _remaining=participants;
        private readonly int _total=participants;
        private readonly TaskCompletionSource _release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Arrivals=>_total-Volatile.Read(ref _remaining);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,InterceptionResult<DbDataReader> result,CancellationToken cancellationToken=default)
        {
            if(command.CommandText.Contains("UPDLOCK",StringComparison.Ordinal) && command.CommandText.Contains("InventoryItems",StringComparison.Ordinal))
            {
                if(Interlocked.Decrement(ref _remaining)==0) _release.TrySetResult();
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(20),cancellationToken);
            }
            return result;
        }
    }
    [Theory]
    [InlineData(1,8)]
    [InlineData(3,12)]
    public async Task Many_independent_buyers_never_oversell_and_losers_keep_their_carts(int capacity,int buyers)
    {
        var s=await Create(capacity); var owners=Enumerable.Range(0,buyers).Select(_=>Guid.NewGuid()).ToArray();
        var requests=new List<CheckoutRequest>();
        foreach(var owner in owners) requests.Add(await Fill(s,owner));
        var gate=new StockBarrier(buyers);
        var factory=new Factory(new DbContextOptionsBuilder<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>(fixture.Options).AddInterceptors(gate).Options);
        var results=await Race(owners.Select((owner,i)=>(Func<Task>)(async()=>
            await new SqlCommerce(factory,s.Clock).CheckoutAsync(owner,requests[i],"fanout"))).ToArray());
        Assert.Equal(buyers,gate.Arrivals);
        Assert.Equal(capacity,results.Count(x=>x is null));
        foreach(var error in results.OfType<Exception>()) ExpectedConflict(error);
        await using var db=fixture.CreateDbContext();
        Assert.Equal(capacity,await db.Orders.CountAsync(x=>owners.Contains(x.CustomerId)));
        Assert.Equal(capacity,await db.Reservations.CountAsync(x=>s.Stocks.Contains(x.InventoryItemId)));
        for(var i=0;i<buyers;i++) Assert.Equal(results[i] is null?0:1,(await s.Commerce.CartAsync(owners[i])).Items.Count);
        await Ledger(s);
    }
    [Fact]
    public async Task Overlapping_multi_line_carts_in_reverse_order_commit_one_complete_order()
    {
        var s=await Create(1,2);var other=Guid.NewGuid();
        var a=await Fill(s);var b=await Fill(s,other,true);
        var results=await Race(async()=>await s.Commerce.CheckoutAsync(s.Customer,a,"a"),
            async()=>await new SqlCommerce(fixture,s.Clock).CheckoutAsync(other,b,"b"));
        Assert.Single(results.Where(x=>x is null));ExpectedConflict(Assert.Single(results.OfType<Exception>()));
        await using var db=fixture.CreateDbContext();
        Assert.Equal(2,await db.Reservations.CountAsync(x=>s.Stocks.Contains(x.InventoryItemId)));
        Assert.Equal(1,await db.Orders.CountAsync(x=>x.CustomerId==s.Customer||x.CustomerId==other));
        await Ledger(s);
    }
    [Theory]
    [InlineData("stock")]
    [InlineData("price")]
    [InlineData("retire")]
    public async Task Administrator_edits_racing_checkout_preserve_stock_and_purchase_snapshots(string edit)
    {
        var s=await Create(1);var request=await Fill(s);var actor=Guid.NewGuid();var management=new SqlManagement(fixture,s.Clock);
        var stock=await management.InventoryAsync(s.Stocks[0],default);
        var product=await management.ProductAsync(s.Product,default);var variant=Assert.Single(product.Variants);
        Task Edit()=>edit switch {
            "stock"=>management.AdjustAsync(stock.Id,new(-1,"Count correction",stock.Version),actor,"admin",default),
            "price"=>management.PriceAsync(product.Id,variant.Id,new(30m,variant.Version),actor,"admin",default),
            _=>management.DeleteProductAsync(product.Id,new(product.Version),actor,"admin",default)
        };
        var results=await Race(async()=>await s.Commerce.CheckoutAsync(s.Customer,request,"checkout"),Edit);
        foreach(var error in results.OfType<Exception>()) ExpectedConflict(error);
        Assert.Contains(results,x=>x is null);
        await using var db=fixture.CreateDbContext();
        var orders=await db.Orders.Include(x=>x.Items).Where(x=>x.CustomerId==s.Customer).ToListAsync();
        if(orders.Count>0) Assert.Equal(20m,Assert.Single(Assert.Single(orders).Items).UnitPrice);
        if(edit=="stock")
        {
            var item=await db.InventoryItems.SingleAsync(x=>x.Id==stock.Id);
            Assert.Equal(0,item.Available);Assert.True(item.Reserved is 0 or 1);
        }
        await Ledger(s);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Customer_and_administrator_financial_races_commit_one_return(bool fulfill)
    {
        var s=await Create();var order=await Order(s);
        await s.Commerce.PayAsync(s.Customer,order.OrderId,new(Key(),SimulatedPaymentOutcome.Success),false,"paid");
        var actor=Guid.NewGuid();
        var results=await Race(
            async()=>await s.Commerce.CancelAsync(s.Customer,order.OrderId,new(Key(),"Customer refund"),true,"customer"),
            async()=>{if(fulfill) await s.Commerce.FulfillAsync(actor,order.OrderId,FulfillmentAction.Process,"admin");
                else await ((IAdminCommerce)s.Commerce).CancelAsync(actor,order.OrderId,new(Key(),"Admin refund"),true,"admin",default);});
        Assert.Single(results.Where(x=>x is null)); ExpectedConflict(Assert.Single(results.OfType<Exception>()));
        var current=await s.Commerce.OrderAsync(s.Customer,order.OrderId);
        Assert.Contains(current.Status,new[]{"Refunded","Processing"});
        await using var db=fixture.CreateDbContext();
        Assert.Equal(current.Status=="Refunded"?1:0,await db.Refunds.CountAsync(x=>x.OrderId==order.OrderId));
        Assert.Equal(current.Status=="Refunded"?1:0,await db.Movements.CountAsync(x=>x.OrderId==order.OrderId&&x.Kind==InventoryMovementKind.Returned));
        Assert.Equal(s.Customer,(await db.Orders.SingleAsync(x=>x.Id==order.OrderId)).CustomerId);
        await Ledger(s);
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Settlement_and_expiry_share_the_exact_deadline(int ticks)
    {
        var s=await Create();var order=await Order(s);
        await s.Commerce.PayAsync(s.Customer,order.OrderId,new(Key(),SimulatedPaymentOutcome.Pending),false,"pending");
        s.Clock.Advance(TimeSpan.FromMinutes(10)+TimeSpan.FromTicks(ticks));
        var results=await Race(async()=>await new SqlCommerce(fixture,s.Clock).ExpireAsync(100),
            async()=>await s.Commerce.PayAsync(s.Customer,order.OrderId,new(Key(),SimulatedPaymentOutcome.Success),true,"settle"));
        foreach(var error in results.OfType<Exception>()) ExpectedConflict(error);
        Assert.Equal(ticks<0?"Confirmed":"Failed",(await s.Commerce.OrderAsync(s.Customer,order.OrderId)).Status);
        await Ledger(s);
    }
    private async Task<string> Snapshot(Scenario s,Guid id)
    {
        await using var db=fixture.CreateDbContext();
        return JsonSerializer.Serialize(new {
            Orders=await db.Orders.Where(x=>x.Id==id).Select(x=>new{x.Status}).ToArrayAsync(),
            Payments=await db.Payments.Where(x=>x.OrderId==id).Select(x=>new{x.Id,x.State,x.Amount,x.CompletedAtUtc}).ToArrayAsync(),
            Refunds=await db.Refunds.Where(x=>x.OrderId==id).Select(x=>new{x.Id,x.Amount}).ToArrayAsync(),
            Reservations=await db.Reservations.Where(x=>x.OrderId==id).OrderBy(x=>x.Id).Select(x=>new{x.Id,x.Status}).ToArrayAsync(),
            Stock=await db.InventoryItems.Where(x=>s.Stocks.Contains(x.Id)).OrderBy(x=>x.Id).Select(x=>new{x.Id,x.Available,x.Reserved,x.Sold}).ToArrayAsync(),
            Movements=await db.Movements.Where(x=>x.OrderId==id).CountAsync(),
            Receipts=await db.CommerceOperations.Where(x=>x.OrderId==id).CountAsync(),
            Audit=await db.AuditLogs.Where(x=>x.ResourceId==id).CountAsync(),
            History=await db.Orders.Where(x=>x.Id==id).Select(x=>x.History.Count).SingleAsync()
        });
    }
    private async Task Trigger(string name,string table,string body,bool create)
    {
        // Only internally generated names/IDs in this fixture's disposable DB.
        await using var db=fixture.CreateDbContext(); await db.Database.OpenConnectionAsync();
        await using var command=db.Database.GetDbConnection().CreateCommand();
        command.CommandText=create?$"CREATE TRIGGER [reliability].[{name}] ON {table} AFTER INSERT AS BEGIN {body} END":$"DROP TRIGGER [reliability].[{name}]";
        // A trigger must use the same schema as its target.
        command.CommandText=command.CommandText.Replace("[reliability].",table.StartsWith("[inventory]")?"[inventory].":"[reliability].");
        await command.ExecuteNonQueryAsync();
    }
    [Theory]
    [InlineData("cancel")]
    [InlineData("refund")]
    [InlineData("settle")]
    public async Task Financial_receipt_failure_rolls_back_every_effect_and_same_command_recovers(string operation)
    {
        var s=await Create(3,2);var order=await Order(s);var key=Key();
        if(operation=="refund") await s.Commerce.PayAsync(s.Customer,order.OrderId,new(Key(),SimulatedPaymentOutcome.Success),false,"paid");
        if(operation=="settle") await s.Commerce.PayAsync(s.Customer,order.OrderId,new(Key(),SimulatedPaymentOutcome.Pending),false,"pending");
        Task Execute()=>operation=="settle"
            ? s.Commerce.PayAsync(s.Customer,order.OrderId,new(key,SimulatedPaymentOutcome.Success),true,"recovery")
            : s.Commerce.CancelAsync(s.Customer,order.OrderId,new(key,"Recover original command"),operation=="refund","recovery");
        var before=await Snapshot(s,order.OrderId);var trigger="Phase6_"+Key();
        await Trigger(trigger,"[reliability].[CommerceOperations]",$"IF EXISTS(SELECT 1 FROM inserted WHERE OrderId='{order.OrderId:D}') THROW 51001, 'Injected transaction fault', 1;",true);
        try{await Assert.ThrowsAsync<DbUpdateException>(Execute);}
        finally{await Trigger(trigger,"[reliability].[CommerceOperations]","",false);}
        Assert.Equal(before,await Snapshot(s,order.OrderId));await Ledger(s);
        await Execute();var recovered=await Snapshot(s,order.OrderId);await Execute();
        Assert.Equal(recovered,await Snapshot(s,order.OrderId));await Ledger(s);
    }
    [Fact]
    public async Task Expiry_failure_is_rolled_back_logged_and_does_not_block_other_candidates()
    {
        var s=await Create();var failed=await Order(s);
        await s.Commerce.PayAsync(s.Customer,failed.OrderId,new(Key(),SimulatedPaymentOutcome.Pending),false,"pending");
        var healthyScenario=await Create();var healthy=await Order(healthyScenario);
        s.Clock.Advance(healthy.ReservationExpiresAtUtc-s.Clock.GetUtcNow());var before=await Snapshot(s,failed.OrderId);
        var trigger="Phase6_"+Key();var errors=new Errors();
        await Trigger(trigger,"[inventory].[InventoryMovements]",$"IF EXISTS(SELECT 1 FROM inserted WHERE OrderId='{failed.OrderId:D}') THROW 51001, 'Injected expiry fault', 1;",true);
        try
        {
            Assert.Equal(1,await new SqlCommerce(fixture,s.Clock,errors).ExpireAsync(100));
            Assert.Equal(before,await Snapshot(s,failed.OrderId));Assert.Single(errors.Messages);
            Assert.Contains(failed.OrderId.ToString(),errors.Messages[0]);
            Assert.Equal("Failed",(await s.Commerce.OrderAsync(await Owner(healthy.OrderId),healthy.OrderId)).Status);
        }
        finally{await Trigger(trigger,"[inventory].[InventoryMovements]","",false);}
        Assert.Equal(1,await new SqlCommerce(fixture,s.Clock).ExpireAsync(100));
        Assert.Equal(0,await s.Commerce.ExpireAsync(100));await Ledger(s);
    }
    private async Task<Guid> Owner(Guid id)
    {await using var db=fixture.CreateDbContext();return await db.Orders.Where(x=>x.Id==id).Select(x=>x.CustomerId).SingleAsync();}

}
