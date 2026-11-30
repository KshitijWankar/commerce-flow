using CommerceFlow.Domain.Distributed;
namespace CommerceFlow.UnitTests;

public sealed class CheckoutProcessTests
{
    private readonly DateTimeOffset _now = new(2026, 11, 26, 0, 0, 0, TimeSpan.Zero);
    private CheckoutProcess Start() => new(Guid.NewGuid(), Guid.NewGuid(), 25, _now, _now.AddMinutes(10));
    private Guid Authorize(CheckoutProcess p, string outcome = "Success")
    { p.Apply(CheckoutSignal.Reserved, p.OperationId, _now); var operation = Guid.NewGuid(); p.Pay(operation, outcome, false, _now); return operation; }
    [Fact]
    public void Confirmation_requires_stock_commit_then_money_capture()
    {
        var p = Start(); var op = Authorize(p);
        Assert.Empty(p.Apply(CheckoutSignal.PaymentCompleted, op, _now)); Assert.Equal(CheckoutPhase.Authorizing, p.Phase);
        Assert.Equal([CheckoutWork.CommitStock], p.Apply(CheckoutSignal.Authorized, op, _now));
        Assert.Equal([CheckoutWork.Capture], p.Apply(CheckoutSignal.StockCommitted, op, _now));
        p.Apply(CheckoutSignal.PaymentCompleted, op, _now); Assert.Equal(CheckoutPhase.Confirmed, p.Phase);
    }
    [Fact]
    public void Cancellation_is_not_terminal_until_both_compensations_commit()
    {
        var p = Start(); var cancelled = Guid.NewGuid(); Assert.Equal(2, p.Cancel(cancelled, false, _now).Count);
        p.Apply(CheckoutSignal.StockCancelled, cancelled, _now); Assert.Equal(CheckoutPhase.Compensating, p.Phase);
        p.Apply(CheckoutSignal.PaymentCancelled, cancelled, _now); Assert.Equal(CheckoutPhase.Cancelled, p.Phase);
    }
    [Fact]
    public void Late_success_cannot_resurrect_a_cancelled_checkout()
    {
        var p = Start(); var op = Authorize(p); var cancel = Guid.NewGuid(); p.Cancel(cancel, false, _now);
        Assert.Empty(p.Apply(CheckoutSignal.PaymentCompleted, op, _now));
        p.Apply(CheckoutSignal.PaymentCancelled, cancel, _now); p.Apply(CheckoutSignal.StockCancelled, cancel, _now);
        p.Apply(CheckoutSignal.Authorized, op, _now); Assert.Equal(CheckoutPhase.Cancelled, p.Phase);
    }
    [Fact]
    public void Timeout_after_ambiguous_capture_reconciles_instead_of_assuming_no_charge()
    {
        var p = Start(); var op = Authorize(p); p.Apply(CheckoutSignal.Authorized, op, _now); p.Apply(CheckoutSignal.StockCommitted, op, _now);
        var work = p.Timeout(_now.AddMinutes(10)); Assert.Contains(CheckoutWork.CancelPayment, work); Assert.Contains(CheckoutWork.CancelStock, work);
        Assert.Equal(CheckoutPhase.Compensating, p.Phase);
        p.Apply(CheckoutSignal.PaymentCompleted, op, _now.AddMinutes(10)); Assert.Equal(CheckoutPhase.Compensating, p.Phase);
    }
    [Theory]
    [InlineData(CheckoutSignal.ReservationRejected)]
    [InlineData(CheckoutSignal.PaymentFailed)]
    public void Failure_does_not_skip_inventory_and_financial_cleanup(CheckoutSignal signal)
    {
        var p = Start(); if (signal == CheckoutSignal.PaymentFailed) Authorize(p);
        var work = p.Apply(signal, p.OperationId, _now); Assert.Equal(2, work.Count); Assert.Equal(CheckoutPhase.Compensating, p.Phase);
    }
    [Fact]
    public void Pending_simulation_requires_explicit_settlement_and_a_new_operation()
    {
        var p = Start(); var op = Authorize(p, "Pending"); p.Apply(CheckoutSignal.Pending, op, _now); var settle = Guid.NewGuid();
        Assert.Equal([CheckoutWork.Settle], p.Pay(settle, "Success", true, _now));
        Assert.Empty(p.Apply(CheckoutSignal.Authorized, op, _now)); Assert.Equal(CheckoutPhase.Authorizing, p.Phase);
        Assert.Equal([CheckoutWork.CommitStock], p.Apply(CheckoutSignal.Authorized, settle, _now));
    }
    [Fact]
    public void Fulfillment_is_blocked_during_refund_and_refund_requires_a_confirmed_order()
    {
        var p = Start(); Assert.Throws<InvalidOperationException>(() => p.Cancel(Guid.NewGuid(), true, _now)); var op = Authorize(p);
        p.Apply(CheckoutSignal.Authorized, op, _now); p.Apply(CheckoutSignal.StockCommitted, op, _now); p.Apply(CheckoutSignal.PaymentCompleted, op, _now);
        var refund = Guid.NewGuid(); p.Cancel(refund, true, _now); Assert.Throws<InvalidOperationException>(() => p.Fulfill("Process"));
        p.Apply(CheckoutSignal.StockCancelled, refund, _now); p.Apply(CheckoutSignal.PaymentCancelled, refund, _now); Assert.Equal(CheckoutPhase.Refunded, p.Phase);
    }
    [Fact]
    public void Payment_at_deadline_and_invalid_settlement_are_rejected()
    {
        var p = Start(); p.Apply(CheckoutSignal.Reserved, p.OperationId, _now);
        Assert.Throws<InvalidOperationException>(() => p.Pay(Guid.NewGuid(), "Success", false, _now.AddMinutes(10)));
        Assert.Throws<InvalidOperationException>(() => p.Pay(Guid.NewGuid(), "Success", true, _now));
    }
}
