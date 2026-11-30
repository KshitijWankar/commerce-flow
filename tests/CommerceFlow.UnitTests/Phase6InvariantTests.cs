using CommerceFlow.Domain.Inventory;
namespace CommerceFlow.UnitTests;

public sealed class Phase6InvariantTests
{
    [Theory]
    [InlineData(17)]
    [InlineData(239)]
    [InlineData(1009)]
    public void Mixed_reservation_outcomes_reconcile_the_ledger_and_ignore_terminal_replay(int seed)
    {
        var random=new Random(seed);var now=DateTimeOffset.UtcNow;
        var stock=new InventoryItem(Guid.NewGuid(),Guid.NewGuid(),200,now);
        for(var i=0;i<40;i++)
        {
            now=now.AddMinutes(11);
            var quantity=random.Next(1,4);
            var reservation=stock.Reserve(Guid.NewGuid(),Guid.NewGuid(),quantity,now,TimeSpan.FromMinutes(10));
            switch(random.Next(3))
            {
                case 0:
                    Assert.True(reservation.Release(stock,now));
                    Assert.False(reservation.Release(stock,now));break;
                case 1:
                    Assert.True(reservation.Expire(stock,now.AddMinutes(10)));
                    Assert.False(reservation.Expire(stock,now.AddMinutes(10)));break;
                default:
                    Assert.True(reservation.Capture(stock,now));
                    Assert.False(reservation.Capture(stock,now));
                    if(random.Next(2)==0)
                    {
                        Assert.True(reservation.ReturnCaptured(stock,Guid.NewGuid(),"Accepted return",now));
                        Assert.False(reservation.ReturnCaptured(stock,Guid.NewGuid(),"Replay",now));
                    }
                    break;
            }
            Assert.Equal(200,stock.Available+stock.Reserved+stock.Sold);
            Assert.Equal(0,stock.Reserved);
            Assert.Equal((long)stock.Available,stock.Movements.Sum(x=>(long)x.AvailableDelta));
            Assert.Equal((long)stock.Reserved,stock.Movements.Sum(x=>(long)x.ReservedDelta));
            Assert.Equal((long)stock.Sold,stock.Movements.Sum(x=>(long)x.SoldDelta));
        }
    }
}
