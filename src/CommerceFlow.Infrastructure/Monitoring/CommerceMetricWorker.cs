using System.Diagnostics.Metrics;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace CommerceFlow.Infrastructure.Monitoring;

public sealed class CommerceMetricWorker(IDbContextFactory<CommerceFlowDbContext> factory,TimeProvider clock,ILogger<CommerceMetricWorker> log):BackgroundService
{
    private readonly Meter _meter=new("CommerceFlow.Operations");
    private long _pending;private long _quarantined;private double _duration;
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _meter.CreateObservableGauge("commerce.outbox.pending",()=>Interlocked.Read(ref _pending));
        _meter.CreateObservableGauge("commerce.inbox.quarantined",()=>Interlocked.Read(ref _quarantined));
        _meter.CreateObservableGauge("commerce.order.confirmation.duration",()=>Volatile.Read(ref _duration),"s","Mean persisted duration of the latest 100 confirmations.");
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(10),clock);
        try
        {
            do
            {
                try
                {
                    await using var db=await factory.CreateDbContextAsync(ct);
                    Interlocked.Exchange(ref _pending,await db.Set<OutgoingMessage>().LongCountAsync(x=>x.PublishedAtUtc==null,ct));
                    Interlocked.Exchange(ref _quarantined,await db.Set<IncomingMessage>().LongCountAsync(x=>x.State=="Quarantined",ct));
                    var durations=await db.Orders.SelectMany(o=>o.History.Where(h=>h.To==OrderStatus.Confirmed),
                        (o,h)=>new{h.OccurredAtUtc,Seconds=EF.Functions.DateDiffSecond(o.CreatedAtUtc,h.OccurredAtUtc)})
                        .OrderByDescending(x=>x.OccurredAtUtc).Take(100).Select(x=>x.Seconds).ToArrayAsync(ct);
                    Volatile.Write(ref _duration,durations.Length==0?0:durations.Average());
                }
                catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
                catch(Exception){log.LogWarning("Commerce metric snapshot unavailable.");}
            }while(await timer.WaitForNextTickAsync(ct));
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }
    public override void Dispose(){_meter.Dispose();base.Dispose();}
}
