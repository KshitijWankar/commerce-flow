using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
namespace CommerceFlow.Notifications.Infrastructure;

public sealed class SqlDeliveries(IDbContextFactory<NotificationDbContext> factory,IDataProtectionProvider protection,
    IDeliverySink sink,TimeProvider clock,ILogger<SqlDeliveries> log):IDeliveries
{
    private readonly IDataProtector _protector=protection.CreateProtector("notifications.delivery-payload.v1");
    public async Task<DeliveryAcceptedDto> SubmitAsync(string client,SubmitDeliveryRequest request,CancellationToken ct=default)
    {
        Validator.ValidateObject(request,new ValidationContext(request),true);
        if(request.DeliveryId==Guid.Empty)throw new ArgumentException("Delivery ID required.");
        var canonical=JsonSerializer.Serialize(request);
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var resource="Notifications:delivery:"+request.DeliveryId.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result=sys.sp_getapplock @Resource={resource},@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
            IF @result<0 THROW 51000,'Delivery contention',1;
            """,ct);
        var existing=await db.Jobs.SingleOrDefaultAsync(x=>x.Id==request.DeliveryId,ct);
        if(existing is not null)
        {
            if(existing.ClientId!=client)throw new DeliveryHiddenException();
            if(existing.Fingerprint!=hash)throw new DeliveryConflictException();
            // Receipt means accepted, not a promise that delivery has completed.
            return new(existing.Id,"Accepted");
        }
        var job=new DeliveryJob(request.DeliveryId,client,hash,_protector.Protect(canonical),request.CorrelationId,request.ExpiresAtUtc,clock.GetUtcNow());
        db.Jobs.Add(job);db.Audits.Add(new(job,"Accepted",clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return new(job.Id,"Accepted");
    }
    public async Task<DeliveryStatusDto?> StatusAsync(string client,Guid id,CancellationToken ct=default)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.Jobs.AsNoTracking().Where(x=>x.Id==id&&x.ClientId==client)
            .Select(x=>new DeliveryStatusDto(x.Id,x.State.ToString(),x.Attempts,x.ExpiresAtUtc,
                x.State==DeliveryState.Pending?(DateTimeOffset?)x.NextAttemptAtUtc:null,x.ErrorCode)).SingleOrDefaultAsync(ct);
    }
    private async Task<DeliveryJob?> Claim(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        var now=clock.GetUtcNow();
        var job=await db.Jobs.FromSqlInterpolated($"""
            SELECT TOP(1) * FROM [notifications].[DeliveryJobs] WITH (UPDLOCK,READPAST,ROWLOCK)
            WHERE [State] IN (0,1) AND ([ExpiresAtUtc]<={now} OR
                ([State]=0 AND [NextAttemptAtUtc]<={now}) OR ([State]=1 AND [LeaseUntilUtc]<={now}))
            ORDER BY [NextAttemptAtUtc],[Id]
            """).FirstOrDefaultAsync(ct);
        if(job is null)return null;
        var claimed=job.Claim(now);db.Audits.Add(new(job,claimed?"Claimed":job.State.ToString(),now));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return job;
    }
    private async Task Finish(Guid id,Guid lease,bool success,string? code,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        var job=await db.Jobs.FromSqlInterpolated($"SELECT * FROM [notifications].[DeliveryJobs] WITH (UPDLOCK,ROWLOCK) WHERE [Id]={id}").SingleAsync(ct);
        var now=clock.GetUtcNow();
        if(job.Complete(lease,success,code,now))
        {
            db.Audits.Add(new(job,job.State==DeliveryState.Pending?"RetryScheduled":job.State.ToString(),now));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
    public async Task<int> DispatchAsync(int batchSize,CancellationToken ct=default)
    {
        if(batchSize is <1 or >50)throw new ArgumentOutOfRangeException(nameof(batchSize));
        var processed=0;
        for(var i=0;i<batchSize;i++)
        {
            ct.ThrowIfCancellationRequested();var job=await Claim(ct);if(job is null)break;processed++;
            if(job.State!=DeliveryState.Processing)continue;
            var lease=job.LeaseId!.Value;var success=false;string? code=null;
            try
            {
                var envelope=JsonSerializer.Deserialize<SubmitDeliveryRequest>(_protector.Unprotect(job.ProtectedPayload!))
                    ??throw new CryptographicException();
                await sink.WriteAsync(new(job.Id,envelope.Recipient,envelope.Token,envelope.ExpiresAtUtc),ct);success=true;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(CryptographicException){code="payload_unavailable";}
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException)
            {code="delivery_unavailable";}
            await Finish(job.Id,lease,success,code,ct);
            if(!success)log.LogWarning("Notification delivery attempt failed for {DeliveryId}; code {ErrorCode}.",job.Id,code);
        }
        await sink.PurgeExpiredAsync(clock.GetUtcNow(),ct);return processed;
    }
}
