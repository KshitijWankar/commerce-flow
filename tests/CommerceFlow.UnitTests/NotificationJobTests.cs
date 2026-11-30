using CommerceFlow.Notifications.Domain;
namespace CommerceFlow.UnitTests;
public sealed class NotificationJobTests
{
    private static readonly DateTimeOffset Now=new(2026,11,26,0,0,0,TimeSpan.Zero);
    private static DeliveryJob Job()=>new(Guid.NewGuid(),"commerce-api",new string('A',64),"protected","correlation",Now.AddMinutes(15),Now);
    [Fact] public void Claim_lease_blocks_competitors_and_stale_completion_cannot_overwrite_new_owner()
    {
        var job=Job();Assert.True(job.Claim(Now));var first=job.LeaseId!.Value;
        Assert.False(job.Claim(Now.AddSeconds(29)));Assert.True(job.Claim(Now.AddSeconds(30)));var second=job.LeaseId!.Value;
        Assert.NotEqual(first,second);Assert.False(job.Complete(first,true,null,Now.AddSeconds(31)));
        Assert.True(job.Complete(second,true,null,Now.AddSeconds(31)));Assert.Equal(DeliveryState.Delivered,job.State);
        Assert.Null(job.ProtectedPayload);Assert.False(job.Claim(Now.AddSeconds(32)));
    }
    [Fact] public void Bounded_retries_wait_and_terminal_failure_erases_credential_payload()
    {
        var job=Job();var now=Now;
        for(var i=1;i<=3;i++)
        {
            Assert.True(job.Claim(now));Assert.Equal(i,job.Attempts);
            Assert.True(job.Complete(job.LeaseId!.Value,false,"delivery_unavailable",now));
            if(i<3){Assert.False(job.Claim(now.AddSeconds(i*5-1)));now=now.AddSeconds(i*5);}
        }
        Assert.Equal(DeliveryState.Failed,job.State);Assert.Null(job.ProtectedPayload);Assert.Null(job.LeaseId);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void Expiry_at_exact_deadline_purges_payload_and_prevents_delivery(bool claimed)
    {
        var job=Job();if(claimed){job.Claim(Now);Assert.True(job.Complete(job.LeaseId!.Value,true,null,Now.AddMinutes(15)));}
        else Assert.False(job.Claim(Now.AddMinutes(15)));
        Assert.Equal(DeliveryState.Expired,job.State);Assert.Null(job.ProtectedPayload);
    }
    [Theory][InlineData(-1)][InlineData(0)][InlineData(16)]
    public void Invalid_expiry_cannot_create_a_job(int minutes) =>
        Assert.Throws<ArgumentException>(()=>new DeliveryJob(Guid.NewGuid(),"commerce-api",new string('A',64),"cipher","corr",Now.AddMinutes(minutes),Now));
}

