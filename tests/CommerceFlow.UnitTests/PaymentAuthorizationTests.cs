using CommerceFlow.Domain.Distributed;
namespace CommerceFlow.UnitTests;

public sealed class PaymentAuthorizationTests
{
    private readonly DateTimeOffset _now = new(2026, 11, 26, 0, 0, 0, TimeSpan.Zero);
    private PaymentAuthorization Start() => new(Guid.NewGuid(), Guid.NewGuid(), 25, new string('A', 64), _now.AddMinutes(10));
    [Fact]
    public void Authorization_is_not_capture_and_capture_can_apply_only_once()
    {
        var p = Start(); p.Authorize("Success", false, _now); Assert.Equal("Authorized", p.State);
        Assert.True(p.Capture(_now)); Assert.False(p.Capture(_now)); Assert.Equal("Captured", p.State);
    }
    [Fact]
    public void Cancel_before_authorization_is_a_permanent_fence()
    {
        var p = Start(); p.Cancel(false); p.Authorize("Success", false, _now); Assert.False(p.Capture(_now)); Assert.Equal("Cancelled", p.State);
    }
    [Fact]
    public void Captured_funds_require_refund_evidence_and_cannot_be_charged_again()
    {
        var p = Start(); p.Authorize("Success", false, _now); p.Capture(_now);
        Assert.Throws<InvalidOperationException>(() => p.Cancel(false)); Assert.Equal("Captured", p.State);
        p.Cancel(true); p.Cancel(true); Assert.False(p.Capture(_now)); Assert.Equal("Refunded", p.State);
    }
    [Fact]
    public void Authorization_expiry_blocks_capture_even_if_the_expiry_worker_is_stopped()
    {
        var p = Start(); p.Authorize("Success", false, _now); Assert.False(p.Capture(_now.AddMinutes(10))); Assert.Equal("Failed", p.State);
    }
    [Fact]
    public void Pending_simulation_requires_one_valid_settlement()
    {
        var p = Start(); p.Authorize("Pending", false, _now); Assert.False(p.Capture(_now));
        Assert.Throws<ArgumentException>(() => p.Authorize("Pending", true, _now)); p.Authorize("Success", true, _now); p.Authorize("Failure", true, _now); Assert.True(p.Capture(_now));
    }
    [Fact]
    public void Zero_value_payment_still_requires_capture_and_refund_evidence()
    {
        var payment=new PaymentAuthorization(Guid.NewGuid(),Guid.NewGuid(),0,new string('A',64),_now.AddMinutes(10));
        payment.Authorize("Success",false,_now);Assert.Equal("Authorized",payment.State);
        Assert.True(payment.Capture(_now));Assert.Equal("Captured",payment.State);
        Assert.Throws<InvalidOperationException>(()=>payment.Cancel(false));Assert.Equal("Captured",payment.State);
        payment.Cancel(true);Assert.Equal("Refunded",payment.State);Assert.False(payment.Capture(_now));
    }
}
