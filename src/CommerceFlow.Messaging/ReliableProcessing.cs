using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
namespace CommerceFlow.Messaging;

// The caller acknowledges only after this method durably commits business work
// or its bounded retry/quarantine handoff. SQL failure propagates to the broker.
public sealed class ReliableConsumer<T>(IDbContextFactory<T> factory,ICommerceConsumer<T> handler,TimeProvider clock,
    ILogger<ReliableConsumer<T>> log) where T:DbContext
{
    private static TimeSpan Delay(int failures)=>failures switch {
        1=>TimeSpan.FromMilliseconds(100),2=>TimeSpan.FromMilliseconds(300),3=>TimeSpan.FromSeconds(5),
        4=>TimeSpan.FromSeconds(30),_=>TimeSpan.FromSeconds(120)
    };
    public async Task AcceptAsync(CommerceMessage message,int attemptToken,CancellationToken ct=default)
    {
        var body=MessageSchema.Serialize(message);var hash=MessageSchema.Hash(body);
        if(message.Destination!=handler.Name||attemptToken<0)throw new ArgumentException("Wrong consumer route.");
        try
        {
            await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
            await MessageSchema.Lock(db,$"inbox:{handler.Name}:{message.MessageId:N}",ct);
            var inbox=await db.Set<IncomingMessage>().SingleOrDefaultAsync(x=>x.Id==message.MessageId&&x.Consumer==handler.Name,ct);
            if(inbox is not null)
            {
                if(inbox.Hash!=hash)throw new ArgumentException("Message identity/content conflict.");
                if(inbox.State!="Retry"||inbox.AttemptToken!=attemptToken)return;
                if(inbox.DueAtUtc>clock.GetUtcNow())return;
            }
            else
            {
                if(attemptToken!=0)throw new ArgumentException("Unknown retry generation.");
                inbox=new(){Id=message.MessageId,Consumer=handler.Name,Hash=hash,Body=body,CreatedAtUtc=clock.GetUtcNow()};db.Add(inbox);
            }
            await MessageSchema.Lock(db,$"order:{message.OrderId:N}",ct);
            using var activity=MessageTracing.Consume(message.TraceParent);
            activity.SetTag("commerce.order_id",message.OrderId.ToString("D"));activity.SetTag("messaging.message_id",message.MessageId.ToString("D"));
            await handler.ApplyAsync(db,message,ct);
            inbox.State="Completed";inbox.Body="";inbox.ErrorCode=null;
            db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Action="Consumed",AtUtc=clock.GetUtcNow()});
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            log.LogInformation("Consumed {MessageId} for {OrderId} by {Consumer}",message.MessageId,message.OrderId,handler.Name);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception error)
        {
            // No address, payload, exception text or token enters logs/audit.
            await RecordFailure(message,body,hash,attemptToken,error is ArgumentException,ct);
        }
    }
    private async Task RecordFailure(CommerceMessage message,string body,string hash,int attemptToken,bool poison,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        await MessageSchema.Lock(db,$"inbox:{handler.Name}:{message.MessageId:N}",ct);
        var row=await db.Set<IncomingMessage>().SingleOrDefaultAsync(x=>x.Id==message.MessageId&&x.Consumer==handler.Name,ct);
        if(row is null&&attemptToken!=0)
        {
            // A local retry route is trusted only when SQL already owns that
            // exact message. Never turn fabricated retry work into replayable
            // business authority through administrator quarantine recovery.
            var rejected=CommerceMessage.Identity($"unknown-retry:{handler.Name}:{message.MessageId:N}:{attemptToken}:{hash}");
            if(!await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==rejected&&x.Consumer==handler.Name,ct))
            {
                db.Add(new IncomingMessage{Id=rejected,Consumer=handler.Name,Hash=hash,Body="",State="Quarantined",ErrorCode="unknown_retry_generation",CreatedAtUtc=clock.GetUtcNow(),DueAtUtc=clock.GetUtcNow()});
                db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Action="UnknownRetryRejected",AtUtc=clock.GetUtcNow()});
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return;
        }
        if(row is not null&&row.Hash!=hash)
        {
            var conflictId=CommerceMessage.Identity($"conflict:{handler.Name}:{message.MessageId:N}:{hash}");
            if(!await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==conflictId&&x.Consumer==handler.Name,ct))
            {
                db.Add(new IncomingMessage{Id=conflictId,Consumer=handler.Name,Hash=hash,Body="",State="Quarantined",ErrorCode="conflicting_message_identity",CreatedAtUtc=clock.GetUtcNow(),DueAtUtc=clock.GetUtcNow()});
                db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Action="ConflictingDuplicateRejected",AtUtc=clock.GetUtcNow()});
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return;
        }
        if(row is not null&&(row.State!="Retry"||row.AttemptToken!=attemptToken))return;
        if(row is null){row=new(){Id=message.MessageId,Consumer=handler.Name,Hash=hash,Body=body,CreatedAtUtc=clock.GetUtcNow()};db.Add(row);}
        if(row.Hash!=hash)
        {
            // A collision must not destroy the original operation's retry state.
            db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Action="ConflictingDuplicateRejected",AtUtc=clock.GetUtcNow()});
        }
        else
        {
            row.RetryLeaseUntilUtc=null;row.Failures++;row.ErrorCode=poison?"contract_or_ownership_conflict":"processing_unavailable";
            row.State=poison||row.Failures>=6?"Quarantined":"Retry";row.DueAtUtc=clock.GetUtcNow()+Delay(row.Failures);
            db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Action=row.State,AtUtc=clock.GetUtcNow()});
        }
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        log.LogWarning("Message {MessageId} for {OrderId} recorded for {RecoveryState}",message.MessageId,message.OrderId,row.State);
    }
    public async Task QuarantineInvalidAsync(byte[] raw,CancellationToken ct=default)
    {
        var hash=MessageSchema.Hash(Convert.ToBase64String(raw));var id=CommerceMessage.Identity("invalid:"+hash);
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        await MessageSchema.Lock(db,$"inbox:{handler.Name}:{id:N}",ct);
        if(await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==id&&x.Consumer==handler.Name,ct))return;
        db.Add(new IncomingMessage{Id=id,Consumer=handler.Name,Hash=hash,State="Quarantined",Body="",ErrorCode="invalid_contract_or_source",CreatedAtUtc=clock.GetUtcNow(),DueAtUtc=clock.GetUtcNow()});
        db.Add(new MessageAudit{MessageId=id,Action="InvalidEnvelopeQuarantined",AtUtc=clock.GetUtcNow()});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public async Task ReplayAsync(Guid messageId,Guid administrator,string reason,CancellationToken ct=default)
    {
        if(administrator==Guid.Empty||string.IsNullOrWhiteSpace(reason)||reason.Length>256)throw new ArgumentException("Audited replay requires an actor and reason.");
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        await MessageSchema.Lock(db,$"inbox:{handler.Name}:{messageId:N}",ct);
        var row=await db.Set<IncomingMessage>().SingleAsync(x=>x.Id==messageId&&x.Consumer==handler.Name,ct);
        if(row.State!="Quarantined"||row.Body.Length==0)throw new InvalidOperationException("Only quarantined work may be replayed.");
        row.QuarantinePublishedAtUtc=null;row.RetryLeaseUntilUtc=null;row.Generation=checked(row.Generation+1);row.Failures=0;row.State="Retry";row.DueAtUtc=clock.GetUtcNow();
        db.Add(new MessageAudit{MessageId=messageId,Action="AdministratorReplay",Reason=reason,Actor=administrator.ToString("N"),AtUtc=clock.GetUtcNow()});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
}
public sealed class ReliableDispatcher<T>(IDbContextFactory<T> factory,IMessageTransport transport,TimeProvider clock) where T:DbContext
{
    public async Task<int> DispatchAsync(int batch=20,CancellationToken ct=default)
    {
        if(batch is <1 or >100)throw new ArgumentOutOfRangeException(nameof(batch));
        var sent=0;
        for(var i=0;i<batch;i++)
        {
            await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
            var now=clock.GetUtcNow();
            var row=await db.Set<OutgoingMessage>().FromSqlInterpolated($"""
                SELECT TOP(1) * FROM [messaging].[Outbox] WITH(UPDLOCK,READPAST,READCOMMITTEDLOCK)
                WHERE [PublishedAtUtc] IS NULL AND [DueAtUtc]<={now} AND ([LeaseUntilUtc] IS NULL OR [LeaseUntilUtc]<={now})
                ORDER BY [DueAtUtc],[Id]
                """).FirstOrDefaultAsync(ct);
            if(row is null)break;
            var lease=Guid.NewGuid();row.LeaseId=lease;row.LeaseUntilUtc=now.AddSeconds(30);row.Attempts++;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            var message=JsonSerializer.Deserialize<CommerceMessage>(row.Body)??throw new InvalidOperationException("Outbox corrupt.");
            await transport.PublishAsync(message,0,ct);
            await using var committed=await factory.CreateDbContextAsync(ct);
            await committed.Set<OutgoingMessage>().Where(x=>x.Id==row.Id&&x.LeaseId==lease)
                .ExecuteUpdateAsync(x=>x.SetProperty(r=>r.PublishedAtUtc,clock.GetUtcNow()).SetProperty(r=>r.LeaseUntilUtc,(DateTimeOffset?)null),ct);sent++;
        }
        // Retry state itself is durable. Republish can duplicate after an uncertain
        // confirm; attempt generation and inbox success fence its business effect.
        await using var retries=await factory.CreateDbContextAsync(ct);
        var due=await retries.Set<IncomingMessage>().AsNoTracking().Where(x=>x.State=="Retry"&&x.DueAtUtc<=clock.GetUtcNow()&&(x.RetryLeaseUntilUtc==null||x.RetryLeaseUntilUtc<=clock.GetUtcNow()))
            .OrderBy(x=>x.DueAtUtc).Take(batch).ToListAsync(ct);
        foreach(var retry in due)
        {
            await using var claim=await factory.CreateDbContextAsync(ct);
            var claimed=await claim.Set<IncomingMessage>().Where(x=>x.Id==retry.Id&&x.Consumer==retry.Consumer&&x.State=="Retry"&&x.Generation==retry.Generation&&x.Failures==retry.Failures&&x.DueAtUtc<=clock.GetUtcNow()&&(x.RetryLeaseUntilUtc==null||x.RetryLeaseUntilUtc<=clock.GetUtcNow()))
                .ExecuteUpdateAsync(x=>x.SetProperty(r=>r.RetryLeaseUntilUtc,clock.GetUtcNow().AddSeconds(30)),ct);
            if(claimed==0)continue;
            await transport.PublishAsync(JsonSerializer.Deserialize<CommerceMessage>(retry.Body)!,retry.AttemptToken,ct);sent++;
        }
        var quarantined=await retries.Set<IncomingMessage>().AsNoTracking().Where(x=>x.State=="Quarantined"&&x.Body!=""&&x.QuarantinePublishedAtUtc==null).Take(batch).ToListAsync(ct);
        foreach(var row in quarantined)
        {
            await transport.PublishDeadAsync(JsonSerializer.Deserialize<CommerceMessage>(row.Body)!,row.AttemptToken,ct);
            await retries.Set<IncomingMessage>().Where(x=>x.Id==row.Id&&x.Consumer==row.Consumer&&x.Generation==row.Generation&&x.State=="Quarantined")
                .ExecuteUpdateAsync(x=>x.SetProperty(r=>r.QuarantinePublishedAtUtc,clock.GetUtcNow()),ct);
        }
        return sent;
    }
}
