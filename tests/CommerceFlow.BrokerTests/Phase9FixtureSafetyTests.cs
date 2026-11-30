using System.Net;
namespace CommerceFlow.BrokerTests;

public sealed class Phase9FixtureSafetyTests
{
    private static string Root=>Path.Combine(Path.GetTempPath(),"CommerceFlowEvidenceContracts");
    [Theory]
    [InlineData("phase8")]
    [InlineData("phase9")]
    public void Evidence_accepts_only_known_phase_acceptance_worker_directories(string phase)
    {
        var target=Path.Combine(Root,"artifacts",phase,"acceptance-"+new string('a',32),"worker-logs");
        Assert.Equal(Path.GetFullPath(target),FixtureEvidence.WorkerDirectory(Root,target));
        foreach(var run in new[]{"windows-acceptance-","linux-"})
        {
            var phase10=Path.Combine(Root,"artifacts","phase10",run+new string('a',32),"worker-logs");
            Assert.Equal(Path.GetFullPath(phase10),FixtureEvidence.WorkerDirectory(Root,phase10));
        }
    }
    [Theory]
    [InlineData("artifacts/phase10/acceptance-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/worker-logs")]
    [InlineData("artifacts/phase9/operator/worker-logs")]
    [InlineData("artifacts/phase9/acceptance-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/other")]
    [InlineData("../outside/worker-logs")]
    public void Evidence_rejects_unowned_or_escaping_directories(string relative)
    {
        Assert.Throws<InvalidOperationException>(()=>FixtureEvidence.WorkerDirectory(Root,Path.Combine(Root,relative)));
    }
    private sealed class Handler(Func<int,HttpResponseMessage> response):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {ct.ThrowIfCancellationRequested();Assert.Equal(HttpMethod.Delete,request.Method);return Task.FromResult(response(++Calls));}
    }
    [Fact]
    public async Task Owned_delete_recovers_premature_connection_then_known_unready_response()
    {
        using var handler=new Handler(n=>n switch{1=>throw new HttpRequestException("closed pooled connection"),2=>new(HttpStatusCode.ServiceUnavailable),_=>new(HttpStatusCode.NoContent)});
        using var client=new HttpClient(handler){BaseAddress=new("http://localhost/")};using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await RabbitManagementCleanup.DeleteAsync(client,"api/vhosts/owned",budget.Token);Assert.Equal(3,handler.Calls);
    }
    [Fact]
    public async Task Owned_delete_accepts_absence_but_never_ignores_authorization_failure()
    {
        foreach(var status in new[]{HttpStatusCode.NotFound,HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden})
        {
            using var handler=new Handler(_=>new(status));using var client=new HttpClient(handler){BaseAddress=new("http://localhost/")};
            if(status==HttpStatusCode.NotFound)await RabbitManagementCleanup.DeleteAsync(client,"api/vhosts/owned",default);
            else await Assert.ThrowsAsync<HttpRequestException>(()=>RabbitManagementCleanup.DeleteAsync(client,"api/vhosts/owned",default));
            Assert.Equal(1,handler.Calls);
        }
    }
    [Fact]
    public async Task Owned_delete_cannot_retry_forever()
    {
        using var handler=new Handler(_=>new(HttpStatusCode.ServiceUnavailable));using var client=new HttpClient(handler){BaseAddress=new("http://localhost/")};
        using var budget=new CancellationTokenSource();budget.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>RabbitManagementCleanup.DeleteAsync(client,"api/vhosts/owned",budget.Token));
    }
}
