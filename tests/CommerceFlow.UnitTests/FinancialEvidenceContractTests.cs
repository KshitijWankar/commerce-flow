using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.UnitTests;

public sealed class FinancialEvidenceContractTests
{
    [Fact]
    public void Completion_requires_consistent_state_amount_and_precision_even_for_zero_value_orders()
    {
        var now=DateTimeOffset.UtcNow;
        var completion=new CommerceMessage(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            "payments",WorkKind.PaymentCompleted,0,"INR",[new(Guid.NewGuid(),1)],"Success",now,now.AddMinutes(10),
            Money:new("Captured",0,0,"0000000000000001"));
        completion.Validate();
        Assert.Throws<ArgumentException>(()=>(completion with{Money=new("None",0,0,"0000000000000001")}).Validate());
        Assert.Throws<ArgumentException>(()=>(completion with{Amount=1}).Validate());
        Assert.Throws<ArgumentException>(()=>(completion with{Amount=1,Money=new("Captured",1,0.001m,"0000000000000001")}).Validate());
        Assert.Throws<ArgumentException>(()=>(completion with{Kind=WorkKind.PaymentCancelled,Money=new("Authorized",0,0,"0000000000000001")}).Validate());
        Assert.Throws<ArgumentException>(()=>(completion with{Kind=WorkKind.PaymentCancelled,Amount=2,Money=new("Refunded",1,1,"0000000000000001")}).Validate());
        (completion with{Kind=WorkKind.PaymentCancelled,Money=new("Cancelled",0,0,"0000000000000001")}).Validate();
        (completion with{Kind=WorkKind.PaymentCancelled,Money=new("Refunded",0,0,"0000000000000001")}).Validate();
        (completion with{Amount=25,Money=new("Captured",25,0,"0000000000000001")}).Validate();
        (completion with{Kind=WorkKind.PaymentCancelled,Amount=25,Money=new("Refunded",25,25,"0000000000000001")}).Validate();
    }
}
