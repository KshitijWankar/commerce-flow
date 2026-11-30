using System.Collections.Concurrent;
using System.Security.Claims;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
namespace CommerceFlow.Web.Notifications;

[Authorize]
public sealed class NotificationHub(NotificationConnections connections):Hub
{
    public override async Task OnConnectedAsync()
    {
        var http=Context.GetHttpContext()!;
        var owner=Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        var token=await http.GetTokenAsync("access_token");
        var ticket=await http.AuthenticateAsync();
        if(!Guid.TryParse(owner,out var id)||token is null||!connections.Add(Context.ConnectionId,id,token,
            ticket.Properties?.ExpiresUtc??DateTimeOffset.UtcNow,Context.Abort))
        {Context.Abort();return;}
        await Groups.AddToGroupAsync(Context.ConnectionId,"customer:"+id.ToString("N"));
        if(Context.User!.IsInRole("Administrator"))await Groups.AddToGroupAsync(Context.ConnectionId,"administrators");
        await base.OnConnectedAsync();
    }
    public override Task OnDisconnectedAsync(Exception? exception)
    {connections.Remove(Context.ConnectionId);return base.OnDisconnectedAsync(exception);}
    // No client-callable mutation or group-subscription methods.
}
public sealed class NotificationConnections
{
    private sealed record Connection(Guid Owner,string Token,DateTimeOffset Expires,Action Abort);
    private readonly ConcurrentDictionary<string,Connection> _connections=new();
    public bool Add(string id,Guid owner,string token,DateTimeOffset expires,Action abort)=>
        _connections.Count<200&&_connections.TryAdd(id,new(owner,token,expires,abort));
    public void Remove(string id)=>_connections.TryRemove(id,out _);
    public void Disconnect(Guid owner)
    {
        foreach(var entry in _connections.Where(x=>x.Value.Owner==owner))
            if(_connections.TryRemove(entry.Key,out var connection))connection.Abort();
    }
    public async Task RevalidateAsync(AccountApi api,CancellationToken ct)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await Parallel.ForEachAsync(_connections.ToArray(),new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=budget.Token},async(pair,token)=>{
                var valid=false;
                try{valid=pair.Value.Expires>DateTimeOffset.UtcNow&&(await api.CurrentAsync(pair.Value.Token,token))?.Id==pair.Value.Owner;}
                catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
                catch(Exception error) when(error is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException){}
                if(!valid&&_connections.TryRemove(pair.Key,out var connection))connection.Abort();
            });
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {
            // Revalidation must not take minutes during an Identity outage.
            foreach(var pair in _connections.ToArray())if(_connections.TryRemove(pair.Key,out var connection))connection.Abort();
        }

    }
}
public sealed class NotificationConnectionMonitor(IServiceScopeFactory scopes,NotificationConnections connections):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while(await timer.WaitForNextTickAsync(ct))
            {using var scope=scopes.CreateScope();await connections.RevalidateAsync(scope.ServiceProvider.GetRequiredService<AccountApi>(),ct);}
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }
}
