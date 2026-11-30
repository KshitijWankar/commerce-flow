using System.Diagnostics;
using System.Net;
using CommerceFlow.ServiceDefaults;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Serilog.Events;
namespace CommerceFlow.IntegrationTests;

public sealed class Phase9ResilienceObservabilityTests
{
    private sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class Backend(Func<HttpRequestMessage,HttpResponseMessage> send):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {ct.ThrowIfCancellationRequested();Calls++;return Task.FromResult(send(request));}
    }
    [Fact]
    public async Task Only_safe_reads_retry_and_the_breaker_is_scoped_to_the_dependency()
    {
        var clock=new Clock();var backend=new Backend(_=>new(HttpStatusCode.ServiceUnavailable));
        using var client=new HttpClient(new SafeReadResilienceHandler(clock){InnerHandler=backend});
        for(var i=0;i<3;i++)using(await client.GetAsync("https://inventory.example.test/status")){}
        Assert.Equal(6,backend.Calls);
        await Assert.ThrowsAsync<HttpRequestException>(()=>client.GetAsync("https://inventory.example.test/status"));Assert.Equal(6,backend.Calls);
        using(await client.PostAsync("https://inventory.example.test/payment",new StringContent("same-command-key"))){}
        Assert.Equal(7,backend.Calls); // No POST retry, even while the read circuit is open.
        using(await client.GetAsync("https://payments.example.test/status")){}Assert.Equal(9,backend.Calls);
    }
    [Fact]
    public async Task Business_rejection_and_revocation_are_not_retried()
    {
        foreach(var status in new[]{HttpStatusCode.BadRequest,HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden,HttpStatusCode.NotFound,HttpStatusCode.Conflict})
        {
            var backend=new Backend(_=>new(status));using var client=new HttpClient(new SafeReadResilienceHandler(TimeProvider.System){InnerHandler=backend});
            using var response=await client.GetAsync("https://dependency.example.test/status");Assert.Equal(status,response.StatusCode);Assert.Equal(1,backend.Calls);
        }
    }
    [Fact]
    public void Circuit_has_bounded_half_open_recovery_using_controlled_time()
    {
        var clock=new Clock();var circuit=new ReadCircuit(clock);
        for(var i=0;i<3;i++){Assert.True(circuit.Enter());circuit.Complete(false);}
        Assert.False(circuit.Enter());clock.Now=clock.Now.AddSeconds(5);
        Assert.True(circuit.Enter());Assert.False(circuit.Enter());circuit.Complete(true);Assert.True(circuit.Enter());
    }
    [Fact]
    public void Structured_logging_drops_tokens_PII_payloads_and_exception_text()
    {
        var output=new StringWriter();var secret="canary-private-token";var sink=new RestrictedJsonSink("test",output);
        using var logger=new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        logger.Error(new IOException(secret),"Request failed {Token} {Email} {OrderId}",secret,"private@example.test",Guid.NewGuid());
        var json=output.ToString();Assert.DoesNotContain(secret,json);Assert.DoesNotContain("private@example.test",json);Assert.Contains("OrderId",json);Assert.Contains("ExceptionType",json);
    }
    [Fact]
    public void Export_processor_removes_query_credentials_and_exception_detail()
    {
        using var activity=new Activity("test").Start();
        activity.SetTag("url.full","https://user:password@localhost/Orders?token=canary");activity.SetTag("exception.message","secret");activity.SetTag("db.statement","private-sql");activity.SetTag("user.email","private@example.test");
        activity.SetStatus(ActivityStatusCode.Error,"private error");
        new SafeActivityProcessor().OnEnd(activity);
        var tags=string.Join("|",activity.TagObjects.Select(x=>x.Value));Assert.DoesNotContain("canary",tags);Assert.DoesNotContain("password",tags);Assert.DoesNotContain("private",tags);Assert.Null(activity.StatusDescription);
    }
}
