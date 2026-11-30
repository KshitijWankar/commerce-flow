using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace CommerceFlow.Messaging;
// SQL deadline work continues when RabbitMQ is unavailable; it only appends
// durable commands/results, leaving publication to the outbox dispatcher.
public sealed class CommerceMaintenanceWorker(IServiceScopeFactory scopes,TimeProvider clock,ILogger<CommerceMaintenanceWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2),clock);
        try
        {
            while(await timer.WaitForNextTickAsync(stoppingToken))
            {
                try{await using var scope=scopes.CreateAsyncScope();await scope.ServiceProvider.GetRequiredService<ICommerceMaintenance>().RunAsync(stoppingToken);}
                catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
                catch{logger.LogWarning("Deadline maintenance unavailable; SQL deadlines remain authoritative.");}
            }
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}
