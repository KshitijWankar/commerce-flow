using System.Text.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.UnitTests;

public sealed class Phase9NotificationContractTests
{
    private static CommerceNotice Fact()=>new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"OrderStatus","Confirmed",DateTimeOffset.UtcNow);
    [Theory]
    [InlineData("Confirmed")][InlineData("Processing")][InlineData("Shipped")][InlineData("Delivered")]
    [InlineData("Cancelled")][InlineData("Failed")][InlineData("Refunded")]
    public void Only_committed_public_order_states_are_notification_facts(string state)=>(Fact() with{State=state}).Validate();
    [Theory]
    [InlineData("Pending")][InlineData("Authorizing")][InlineData("Capturing")][InlineData("customer@example.test")]
    public void Acceptance_or_free_text_cannot_masquerade_as_a_notification(string state)=>Assert.Throws<ArgumentException>(()=>(Fact() with{State=state}).Validate());
    [Fact]
    public void Notification_audience_and_owner_are_bound_without_financial_or_credential_payloads()
    {
        var fact=Fact();fact.Validate();
        Assert.Throws<ArgumentException>(()=>(fact with{RecipientId=Guid.Empty}).Validate());
        Assert.Throws<ArgumentException>(()=>(fact with{Audience="administrator"}).Validate());
        var admin=fact with{Kind="LowStock",State="Low",Audience="administrator",RecipientId=Guid.Empty};admin.Validate();
        Assert.Throws<ArgumentException>(()=>(admin with{RecipientId=Guid.NewGuid()}).Validate());
        var names=typeof(CommerceNotice).GetProperties().Select(x=>x.Name).ToArray();
        Assert.DoesNotContain("Token",names);Assert.DoesNotContain("Email",names);Assert.DoesNotContain("Amount",names);Assert.DoesNotContain("Address",names);
    }
    [Fact]
    public void Low_stock_fact_has_inventory_authority_and_cannot_be_a_financial_command()
    {
        var id=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        var message=new CommerceMessage(id,Guid.Empty,Guid.Empty,id,id,"inventory",WorkKind.LowStockAlert,0,"INR",[new(Guid.NewGuid(),1)],"Success",now,now.AddDays(30));
        message.Validate();Assert.Equal("inventory",message.ExpectedProducer);Assert.Equal("ordering",message.Destination);
        Assert.Throws<ArgumentException>(()=>(message with{Producer="ordering"}).Validate());
        Assert.Throws<ArgumentException>(()=>(message with{Amount=1}).Validate());
        Assert.Throws<ArgumentException>(()=>(message with{Version=2}).Validate());
        Assert.Throws<ArgumentException>(()=>(message with{OrderId=Guid.NewGuid()}).Validate());
    }
}
