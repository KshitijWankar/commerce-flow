using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CommerceFlow.Transport.RabbitMQ;
namespace CommerceFlow.BrokerTests;
[CollectionDefinition("RealRabbitMQ",DisableParallelization=true)]
public sealed class RealRabbitCollection;

internal sealed class RabbitFixture:IAsyncDisposable
{
    private readonly string _id=Guid.NewGuid().ToString("N");
    public string Vhost {get;}
    private readonly HttpClient _management;
    private readonly Uri _setup;
    private readonly Dictionary<string,(string User,string Password)> _users=[];
    private bool _created;private readonly HashSet<string> _createdUsers=[];
    public RabbitFixture()
    {
        _setup=new(Environment.GetEnvironmentVariable("CF_TEST_RABBIT_SETUP_URI")??throw new InvalidOperationException("Run scripts/verify-phase8.ps1 to create the owned broker fixture."));
        var management=new Uri(Environment.GetEnvironmentVariable("CF_TEST_RABBIT_MANAGEMENT_URL")??throw new InvalidOperationException("Broker management fixture missing."));
        if(!_setup.IsLoopback||!management.IsLoopback)throw new InvalidOperationException("Broker tests only target isolated loopback fixtures.");
        _management=new(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=management,Timeout=TimeSpan.FromSeconds(10)};
        _management.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _management.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Basic",Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(_setup.UserInfo))));
        Vhost="cf_phase8_"+_id;
        foreach(var owner in new[]{"ordering","inventory","payments"})_users[owner]=("cf_"+owner+"_"+_id,Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }
    private async Task Put(string path,object body)
    {using var response=await _management.PutAsJsonAsync(path,body);response.EnsureSuccessStatusCode();}
    public string UriFor(string owner)
    {
        var pair=_users[owner];return $"amqp://{pair.User}:{pair.Password}@{_setup.Host}:{_setup.Port}/{Vhost}";
    }
    private string SetupUri=>$"amqp://{_setup.UserInfo}@{_setup.Host}:{_setup.Port}/{Vhost}";
    public async Task InitializeAsync()
    {
        await Put("api/vhosts/"+Vhost,new{});_created=true;
        var setupUser=Uri.UnescapeDataString(_setup.UserInfo.Split(':')[0]);
        await Put($"api/permissions/{Vhost}/{setupUser}",new{configure=".*",write=".*",read=".*"});
        await RabbitTransport.ProvisionAsync(SetupUri);
        foreach(var (owner,pair) in _users)
        {
            await Put("api/users/"+pair.User,new{password=pair.Password,tags=""});_createdUsers.Add(pair.User);
            await Put($"api/permissions/{Vhost}/{pair.User}",new {
                configure="^$",write=$"^cf\\.{owner}\\.v1$",
                read=$"^cf\\.(ordering|inventory|payments)\\.v1$|^cf\\.{owner}(\\.error)?$"
            });
        }
    }
    public async Task RemoveInventoryRoute()
    {
        var path=$"api/bindings/{Vhost}/e/cf.ordering.v1/q/cf.inventory";
        var bindings=await _management.GetFromJsonAsync<System.Text.Json.JsonElement>(path);
        var binding=bindings.EnumerateArray().Single(x=>x.GetProperty("routing_key").GetString()=="inventory");
        var key=System.Uri.EscapeDataString(binding.GetProperty("properties_key").GetString()!);
        using var deleted=await _management.DeleteAsync(path+"/"+key);deleted.EnsureSuccessStatusCode();
    }
    public async Task<long> Redeliveries(string owner)
    {
        var data=await _management.GetFromJsonAsync<System.Text.Json.JsonElement>($"api/queues/{Vhost}/{RabbitTransport.Queue(owner)}");
        return data.TryGetProperty("message_stats",out var stats)&&stats.TryGetProperty("redeliver",out var count)?count.GetInt64():0;
    }
    private int _observations;
    private void RecordObservation(string json)
    {
        if(Interlocked.Increment(ref _observations)>1000)return;
        var directory=Environment.GetEnvironmentVariable("CF_TEST_PROCESS_ARTIFACTS");if(directory is null)return;
        var repository=new DirectoryInfo(AppContext.BaseDirectory);while(repository is not null&&!File.Exists(Path.Combine(repository.FullName,"CommerceFlow.sln")))repository=repository.Parent;
        if(repository is null)throw new InvalidOperationException("Cannot locate fixture artifact root.");
        var target=FixtureEvidence.WorkerDirectory(repository.FullName,directory);
        Directory.CreateDirectory(target);File.AppendAllText(Path.Combine(target,"management-"+_id+".jsonl"),json+Environment.NewLine);
    }
    public async Task<int> ReadyMessages(string owner,bool error=false,CancellationToken ct=default)
    {
        if(owner is not ("ordering" or "inventory" or "payments"))throw new ArgumentException("Unknown fixture queue owner.");
        var queue=RabbitTransport.Queue(owner)+(error?".error":"");
        try
        {
            using var response=await _management.GetAsync($"api/queues/{Uri.EscapeDataString(Vhost)}/{Uri.EscapeDataString(queue)}",ct);
            return await QueueManagementResponse.ReadReadyAsync(response,Vhost,queue,RecordObservation,ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception errorResponse) when(errorResponse is HttpRequestException or TaskCanceledException)
        {
            RecordObservation(System.Text.Json.JsonSerializer.Serialize(new{AtUtc=DateTimeOffset.UtcNow,Queue=queue,Vhost,Condition="transport_not_ready",Error=errorResponse.GetType().Name}));
            throw new RabbitObservationPendingException($"Management transport not ready for queue {queue} in vhost {Vhost} ({errorResponse.GetType().Name}).");
        }
    }    public async ValueTask DisposeAsync()
    {
        if(Vhost!="cf_phase8_"+_id||!System.Text.RegularExpressions.Regex.IsMatch(_id,"^[a-f0-9]{32}$"))throw new InvalidOperationException("Unsafe broker fixture cleanup.");
        var failures=new List<Exception>();
        try
        {
            var paths=new List<string>();if(_created)paths.Add("api/vhosts/"+Vhost);
            foreach(var user in _createdUsers)
            {
                if(!_users.Values.Any(pair=>pair.User==user))throw new InvalidOperationException("Unsafe fixture user cleanup.");
                paths.Add("api/users/"+user);
            }
            foreach(var path in paths)
            {
                using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try{await RabbitManagementCleanup.DeleteAsync(_management,path,budget.Token);}
                catch(Exception error){failures.Add(error);}
            }
        }
        finally{_management.Dispose();}
        if(failures.Count>0)throw new AggregateException("Owned broker resource cleanup failed.",failures);
    }
}
