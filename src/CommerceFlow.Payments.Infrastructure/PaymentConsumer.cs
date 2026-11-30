using CommerceFlow.Domain.Distributed;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Messaging;
using CommerceFlow.Payments.Application;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Payments.Infrastructure;
public sealed class PaymentConsumer(TimeProvider clock):ICommerceConsumer<PaymentsDbContext>
{
    public string Name=>"payments";
    public async Task ApplyAsync(PaymentsDbContext db,CommerceMessage message,CancellationToken ct)
    {
        if(message.Kind is not (WorkKind.AuthorizePayment or WorkKind.SettlePayment or WorkKind.CapturePayment or WorkKind.CancelOrRefundPayment))throw new ArgumentException("Wrong financial command.");
        var replay=await MessageSchema.Replay(db,message,ct);
        if(replay is not null){await MessageSchema.QueueAsync(db,replay,clock.GetUtcNow(),ct);return;}
        var flow=await db.Processes.SingleOrDefaultAsync(x=>x.OrderId==message.OrderId,ct);
        if(flow is null)
        {flow=new PaymentAuthorization(message.OrderId,message.CustomerId,message.Amount,message.AgreementHash(),message.ExpiresAtUtc);db.Add(flow);}
        if(flow.CustomerId!=message.CustomerId||flow.Amount!=message.Amount||flow.Agreement!=message.AgreementHash())throw new ArgumentException("Financial ownership/content mismatch.");
        var now=clock.GetUtcNow();WorkKind result;
        if(message.Kind==WorkKind.CancelOrRefundPayment)
        {
            if(flow.State=="Captured")
            {
                var payment=await db.Payments.SingleAsync(x=>x.OrderId==message.OrderId,ct);
                db.Add(new Refund(payment,"Saga compensation",now));flow.Cancel(true);
            }
            else flow.Cancel(false);
            result=WorkKind.PaymentCancelled;
        }
        else if(message.Kind==WorkKind.CapturePayment)
        {
            if(flow.Capture(now))
            {
                var payment=new Payment(message.OrderId,message.CustomerId,message.Amount,now);
                payment.Complete(true,"Simulated capture",now);db.Add(payment);
            }

            result=flow.State=="Captured"?WorkKind.PaymentCompleted:WorkKind.PaymentFailed;
        }
        else
        {
            flow.Authorize(message.Outcome,message.Kind==WorkKind.SettlePayment,now);
            result=flow.State switch {"Authorized"=>WorkKind.PaymentAuthorized,"Pending"=>WorkKind.PaymentPending,_=>WorkKind.PaymentFailed};
        }
        await db.SaveChangesAsync(ct);
        var captured=await db.Payments.Where(x=>x.OrderId==message.OrderId&&x.State==PaymentState.Succeeded).SumAsync(x=>(decimal?)x.Amount,ct)??0;
        var refunded=await db.Refunds.Where(x=>x.OrderId==message.OrderId).SumAsync(x=>(decimal?)x.Amount,ct)??0;
        var snapshot=new FinancialSnapshot(flow.State,captured,refunded,Convert.ToHexString(db.Entry(flow).Property<byte[]>("RowVersion").CurrentValue!));
        db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Actor=(message.InitiatorId??message.CustomerId).ToString("N"),Action=message.Kind.ToString(),AtUtc=now});
        var reply=message.Reply(result) with {Money=snapshot};MessageSchema.Receipt(db,message,reply);await MessageSchema.QueueAsync(db,reply,now,ct);
    }
}
public sealed class PaymentQueries(IDbContextFactory<PaymentsDbContext> factory):IPaymentStatus
{
    public async Task<PaymentStatusDto?> FindAsync(Guid order,CancellationToken ct=default)
    {
        await using var db=await factory.CreateDbContextAsync(ct);var f=await db.Processes.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order,ct);
        if(f is null)return null;
        return new(order,f.State,await db.Payments.Where(x=>x.OrderId==order&&x.State==PaymentState.Succeeded).SumAsync(x=>(decimal?)x.Amount,ct)??0,
            await db.Refunds.Where(x=>x.OrderId==order).SumAsync(x=>(decimal?)x.Amount,ct)??0,"INR",f.CustomerId,f.Agreement);
    }
}
