using System.Data.Common;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Infrastructure.Commerce;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CommerceFlow.IntegrationTests;
public sealed partial class Phase6ReliabilitySqlTests
{
    [Fact]
    public async Task Concurrent_expiry_workers_obey_batch_limits_and_restart_drains_persisted_deadlines()
    {
        var s=await Create(5);var orders=new List<Guid>();
        for(var i=0;i<5;i++) orders.Add((await Order(s)).OrderId);
        s.Clock.Advance(TimeSpan.FromMinutes(10));
        var counts=await Task.WhenAll(new SqlCommerce(fixture,s.Clock).ExpireAsync(2),new SqlCommerce(fixture,s.Clock).ExpireAsync(2));
        Assert.All(counts,x=>Assert.InRange(x,0,2));Assert.InRange(counts.Sum(),2,4);
        var total=counts.Sum();
        // New application service instances have no in-memory reservation state.
        while(total<5)
        {
            var count=await new SqlCommerce(fixture,s.Clock).ExpireAsync(2);
            Assert.InRange(count,1,2);total+=count;
        }
        Assert.Equal(0,await s.Commerce.ExpireAsync(2));
        await using var db=fixture.CreateDbContext();
        Assert.Equal(5,await db.Orders.CountAsync(x=>orders.Contains(x.Id)&&x.Status==CommerceFlow.Domain.Ordering.OrderStatus.Failed));
        Assert.Equal(5,await db.Movements.CountAsync(x=>orders.Contains(x.OrderId??Guid.Empty)&&x.Kind==CommerceFlow.Domain.Inventory.InventoryMovementKind.Expired));
        await Ledger(s);
    }
    private sealed class EnteredLock : DbCommandInterceptor
    {
        public TaskCompletionSource Entered {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,CommandEventData eventData,
            InterceptionResult<int> result,CancellationToken cancellationToken=default)
        {
            if(command.CommandText.Contains("sp_getapplock",StringComparison.Ordinal)) Entered.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
    private sealed class Factory(DbContextOptions<CommerceFlowDbContext> options) : IDbContextFactory<CommerceFlowDbContext>
    {public CommerceFlowDbContext CreateDbContext()=>new(options);}
    [Fact]
    public async Task Cancelled_lock_wait_rolls_back_and_does_not_poison_subsequent_payment()
    {
        var s=await Create();var order=await Order(s);var before=await Snapshot(s,order.OrderId);
        await using var blocker=fixture.CreateDbContext();
        await using(var transaction=await blocker.Database.BeginTransactionAsync())
        {
            var resource="CommerceFlow:order:"+order.OrderId.ToString("N");
            await blocker.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result=sys.sp_getapplock @Resource={resource},@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=1000;
                IF @result<0 THROW 51000,'Test lock failed',1;
                """);
            var entered=new EnteredLock();
            var factory=new Factory(new DbContextOptionsBuilder<CommerceFlowDbContext>(fixture.Options).AddInterceptors(entered).Options);
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var waiting=new SqlCommerce(factory,s.Clock).PayAsync(s.Customer,order.OrderId,
                new("cancelled-wait-key",SimulatedPaymentOutcome.Success),false,"cancel-wait",cancel.Token);
            await entered.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await waiting);
            await transaction.RollbackAsync();
        }
        Assert.Equal(before,await Snapshot(s,order.OrderId));
        await s.Commerce.PayAsync(s.Customer,order.OrderId,new("cancelled-wait-key",SimulatedPaymentOutcome.Success),false,"recovered");
        Assert.Equal("Confirmed",(await s.Commerce.OrderAsync(s.Customer,order.OrderId)).Status);await Ledger(s);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Expiry_racing_customer_or_administrator_cancellation_releases_each_line_once(bool administrative)
    {
        var s=await Create(3,2);var order=await Order(s);s.Clock.Advance(TimeSpan.FromMinutes(10));
        var results=await Race(async()=>await new SqlCommerce(fixture,s.Clock).ExpireAsync(100),
            async()=>{
                if(administrative) await ((IAdminCommerce)s.Commerce).CancelAsync(Guid.NewGuid(),order.OrderId,new("expiry-cancel-key","Support"),false,"admin",default);
                else await s.Commerce.CancelAsync(s.Customer,order.OrderId,new("expiry-cancel-key","Buyer"),false,"buyer");
            });
        foreach(var error in results.OfType<Exception>()) ExpectedConflict(error);
        Assert.Contains((await s.Commerce.OrderAsync(s.Customer,order.OrderId)).Status,new[]{"Failed","Cancelled"});
        await using var db=fixture.CreateDbContext();
        Assert.Equal(2,await db.Movements.CountAsync(x=>x.OrderId==order.OrderId&&
            (x.Kind==CommerceFlow.Domain.Inventory.InventoryMovementKind.Released||x.Kind==CommerceFlow.Domain.Inventory.InventoryMovementKind.Expired)));
        Assert.False(await db.Payments.AnyAsync(x=>x.OrderId==order.OrderId));await Ledger(s);
    }
}
