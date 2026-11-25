using CommerceFlow.Domain.Cart;
using CommerceFlow.Domain.Catalog;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Payments;

namespace CommerceFlow.UnitTests;

public class CommerceRuleTests
{
    private static readonly DateTimeOffset Now = new(2026,11,25,12,0,0,TimeSpan.Zero);
    [Fact]
    public void Cart_merges_quantity_and_removes_without_duplicate_lines()
    {
        var cart = new ShoppingCart(Guid.NewGuid(), Now); var variant = Guid.NewGuid();
        cart.Set(variant, 1, Now); cart.Set(variant, 3, Now);
        Assert.Equal(3, Assert.Single(cart.Items).Quantity);
        cart.Remove(variant, Now); Assert.Empty(cart.Items);
    }
    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(1001)]
    public void Invalid_cart_quantity_leaves_cart_intact(int quantity)
    {
        var cart = new ShoppingCart(Guid.NewGuid(), Now);
        Assert.Throws<ArgumentOutOfRangeException>(() => cart.Set(Guid.NewGuid(), quantity, Now));
        Assert.Empty(cart.Items);
    }
    [Fact]
    public void Cart_expires_at_exact_deadline_and_enforces_line_cap()
    {
        var cart = new ShoppingCart(Guid.NewGuid(), Now);
        for(var i=0;i<100;i++) cart.Set(Guid.NewGuid(),1,Now);
        Assert.Throws<InvalidOperationException>(()=>cart.Set(Guid.NewGuid(),1,Now));
        Assert.False(cart.IsExpired(Now.AddDays(30).AddTicks(-1)));
        Assert.True(cart.IsExpired(Now.AddDays(30)));
        cart.Clear(Now.AddDays(31)); Assert.Empty(cart.Items);
        Assert.False(cart.IsExpired(Now.AddDays(31)));
    }
    [Theory] [InlineData(true)] [InlineData(false)]
    public void Payment_terminal_state_cannot_be_reapplied(bool success)
    {
        var payment=new Payment(Guid.NewGuid(),Guid.NewGuid(),10m,Now);
        payment.Complete(success,"Simulation",Now);
        Assert.Throws<InvalidOperationException>(()=>payment.Complete(success,"Replay",Now));
        Assert.Equal(success?PaymentState.Succeeded:PaymentState.Failed,payment.State);
    }
    [Theory] [InlineData(-1)] [InlineData(1.001)]
    public void Invalid_payment_amount_is_rejected(decimal amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(()=>new Payment(Guid.NewGuid(),Guid.NewGuid(),amount,Now));
    [Fact]
    public void Refund_copies_full_captured_amount_and_rejects_pending_payment()
    {
        var payment=new Payment(Guid.NewGuid(),Guid.NewGuid(),12.34m,Now);
        Assert.Throws<InvalidOperationException>(()=>new Refund(payment,"Cancel",Now));
        payment.Complete(true,"Approval",Now);
        var refund=new Refund(payment,"Cancel",Now);
        Assert.Equal(12.34m,refund.Amount); Assert.Equal(payment.Id,refund.PaymentId);
    }
    [Fact]
    public void Free_order_settlement_and_refund_are_explicit_zero_amount_records()
    {
        var payment=new Payment(Guid.NewGuid(),Guid.NewGuid(),0m,Now);
        payment.Complete(true,"Free simulation",Now);
        Assert.Equal(0m,new Refund(payment,"Cancel free order",Now).Amount);
    }
    [Fact]
    public void Captured_stock_returns_once_without_using_reservation_release()
    {
        var stock=new InventoryItem(Guid.NewGuid(),Guid.NewGuid(),2,Now);
        var reservation=stock.Reserve(Guid.NewGuid(),Guid.NewGuid(),2,Now,TimeSpan.FromMinutes(10));
        Assert.Throws<InvalidOperationException>(()=>reservation.ReturnCaptured(stock,Guid.NewGuid(),"Return",Now));
        reservation.Capture(stock,Now);
        Assert.True(reservation.ReturnCaptured(stock,Guid.NewGuid(),"Refund before fulfillment",Now));
        Assert.False(reservation.ReturnCaptured(stock,Guid.NewGuid(),"Replay",Now));
        Assert.Equal((2,0,0),(stock.Available,stock.Reserved,stock.Sold));
        Assert.Equal(InventoryMovementKind.Returned,stock.Movements[^1].Kind);
        Assert.Equal(2L,stock.Movements.Sum(x=>(long)x.AvailableDelta));
    }
}

