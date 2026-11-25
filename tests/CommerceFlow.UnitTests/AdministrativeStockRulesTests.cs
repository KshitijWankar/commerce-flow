using CommerceFlow.Domain.Inventory;
namespace CommerceFlow.UnitTests;
public sealed class AdministrativeStockRulesTests
{
    [Fact]
    public void Count_correction_changes_only_available_stock_and_records_actor_and_reason()
    {
        var now=DateTimeOffset.UtcNow;var actor=Guid.NewGuid();
        var stock=new InventoryItem(Guid.NewGuid(),Guid.NewGuid(),5,now);
        stock.Reserve(Guid.NewGuid(),Guid.NewGuid(),3,now,TimeSpan.FromMinutes(10));
        stock.Adjust(-2,"Damaged units",actor,now);
        Assert.Equal((0,3,0),(stock.Available,stock.Reserved,stock.Sold));
        var movement=stock.Movements.Single(x=>x.Kind==InventoryMovementKind.Adjusted);
        Assert.Equal(-2,movement.AvailableDelta);Assert.Equal(actor,movement.ActorId);Assert.Equal("Damaged units",movement.Reason);
        Assert.Equal(0L,stock.Movements.Sum(x=>(long)x.AvailableDelta));
        Assert.Equal(3L,stock.Movements.Sum(x=>(long)x.ReservedDelta));
        Assert.Throws<ArgumentOutOfRangeException>(()=>stock.Adjust(-1,"Cannot consume reserved units",actor,now));
    }
    [Theory] [InlineData(0)] [InlineData(-6)] [InlineData(int.MaxValue)]
    public void Invalid_adjustment_leaves_counters_and_ledger_unchanged(int delta)
    {
        var now=DateTimeOffset.UtcNow;var stock=new InventoryItem(Guid.NewGuid(),Guid.NewGuid(),5,now);
        Assert.Throws<ArgumentOutOfRangeException>(()=>stock.Adjust(delta,"Count",Guid.NewGuid(),now));
        Assert.Equal(5,stock.Available);Assert.Single(stock.Movements);
    }
}

