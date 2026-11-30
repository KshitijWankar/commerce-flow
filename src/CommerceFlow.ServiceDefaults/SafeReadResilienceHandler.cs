using System.Net;
namespace CommerceFlow.ServiceDefaults;

// A single endpoint circuit is owned by one named client registration.
public sealed class ReadCircuit(TimeProvider clock)
{
    private readonly object _gate=new(); private int _failures; private DateTimeOffset _openUntil; private bool _probe;
    public bool Enter()
    {
        lock(_gate)
        {
            if(_failures<3)return true;
            if(clock.GetUtcNow()<_openUntil||_probe)return false;
            _probe=true;return true;
        }
    }
    public void Abandon(){lock(_gate)_probe=false;}
    public void Complete(bool success)
    {
        lock(_gate)
        {
            _probe=false;
            if(success){_failures=0;return;}
            _failures++;
            if(_failures>=3)_openUntil=clock.GetUtcNow().AddSeconds(5);
        }
    }
}
public sealed class SafeReadResilienceHandler(TimeProvider clock):DelegatingHandler
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,ReadCircuit> _circuits=new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        // An unsafe command is sent once, regardless of current read-circuit state.
        if(request.Method!=HttpMethod.Get&&request.Method!=HttpMethod.Head)return await base.SendAsync(request,ct);
        var authority=request.RequestUri?.GetLeftPart(UriPartial.Authority)??throw new InvalidOperationException("Read dependency requires an absolute URI.");
        if(_circuits.Count>=16&&!_circuits.ContainsKey(authority))throw new InvalidOperationException("Too many configured read dependencies.");
        var circuit=_circuits.GetOrAdd(authority,_=>new ReadCircuit(clock));
        if(!circuit.Enter())throw new HttpRequestException("Read dependency circuit is open.");
        try
        {
            for(var attempt=0;;attempt++)
            {
                using var copy=new HttpRequestMessage(request.Method,request.RequestUri){Version=request.Version,VersionPolicy=request.VersionPolicy};
                foreach(var h in request.Headers)copy.Headers.TryAddWithoutValidation(h.Key,h.Value);
                HttpResponseMessage response;
                try{response=await base.SendAsync(copy,ct);}
                catch(HttpRequestException) when(attempt==0){await Task.Delay(TimeSpan.FromMilliseconds(100),clock,ct);continue;}
                var transient=response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
                if(!transient||attempt==1){circuit.Complete(!transient);return response;}
                response.Dispose();await Task.Delay(TimeSpan.FromMilliseconds(100),clock,ct);
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){circuit.Abandon();throw;}
        catch{circuit.Complete(false);throw;}
    }
}
