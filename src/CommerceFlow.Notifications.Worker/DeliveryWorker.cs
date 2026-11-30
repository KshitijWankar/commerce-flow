using CommerceFlow.Notifications.Application;
namespace CommerceFlow.Notifications.Worker;

public sealed class DeliveryWorker(IServiceScopeFactory scopes,TimeProvider clock,ILogger<DeliveryWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2),clock);
        try
        {
            while(await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope=scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IDeliveries>().DispatchAsync(20,stoppingToken);
                }
                catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
                catch(Exception){log.LogWarning("Notification dispatch unavailable; retrying on next interval.");}
            }
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}
