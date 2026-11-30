using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
namespace CommerceFlow.Transport.RabbitMQ;

public sealed class RabbitWorker<T>(IServiceScopeFactory scopes,RabbitTransport transport,RabbitSettings settings,TimeProvider clock,ILogger<RabbitWorker<T>> log):BackgroundService where T:DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause=1;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var pair=await transport.ConsumerAsync(stoppingToken);
                await using var connection=pair.Connection;await using var channel=pair.Channel;
                var failed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var consumer=new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync+=async(_,delivery)=>{
                    if(failed.Task.IsCompleted)return;
                    var raw=delivery.Body.ToArray();
                    try
                    {
                        await using var scope=scopes.CreateAsyncScope();
                        var handler=scope.ServiceProvider.GetRequiredService<ReliableConsumer<T>>();
                        CommerceMessage? message=null;var attempt=0;
                        try
                        {
                            if(raw.Length>65536)throw new ArgumentException("Message size exceeded.");
                            if(delivery.BasicProperties.Headers?.TryGetValue("attempt",out var value)==true)
                            {
                                if(value is not (int or long))throw new ArgumentException("Invalid attempt header type.");
                                attempt=Convert.ToInt32(value);
                            }
                            if(attempt<0)throw new ArgumentException("Invalid attempt header.");
                            using(var document=JsonDocument.Parse(raw))
                            {
                                if(document.RootElement.ValueKind!=JsonValueKind.Object||!document.RootElement.TryGetProperty("Version",out var version)||version.ValueKind!=JsonValueKind.Number||!version.TryGetInt32(out var number)||number!=1)
                                    throw new ArgumentException("Missing or incompatible contract version.");
                            }
                            message=JsonSerializer.Deserialize<CommerceMessage>(raw)??throw new ArgumentException("Missing message.");message.Validate();
                            var source=attempt>0?settings.Owner:message.Producer;
                            if(delivery.Exchange!=RabbitTransport.Exchange(source)||message.Destination!=settings.Owner)throw new ArgumentException("Wrong message source.");
                        }
                        catch(Exception error) when(error is JsonException or ArgumentException or FormatException or OverflowException)
                        {await handler.QuarantineInvalidAsync(raw,stoppingToken);await channel.BasicAckAsync(delivery.DeliveryTag,false,stoppingToken);return;}
                        await handler.AcceptAsync(message!,attempt,stoppingToken);
                        await channel.BasicAckAsync(delivery.DeliveryTag,false,stoppingToken);
                    }
                    catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
                    catch
                    {
                        // No committed handoff: close the consumer connection.
                        // Unacked work returns to its durable queue; reconnect is
                        // bounded below instead of tight-loop negative requeue.
                        failed.TrySetResult();
                    }
                };
                await channel.BasicConsumeAsync(RabbitTransport.Queue(settings.Owner),false,consumer,stoppingToken);
                transport.ConsumerConnected(true);pause=1;
                using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(500),clock);
                while(connection.IsOpen&&!failed.Task.IsCompleted&&await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await using var scope=scopes.CreateAsyncScope();
                    try
                    {
                        await scope.ServiceProvider.GetRequiredService<ReliableDispatcher<T>>().DispatchAsync(ct:stoppingToken);

                    }
                    catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){throw;}
                    catch{log.LogWarning("Durable work pending for {Owner}; next sweep will retry.",settings.Owner);}
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch{log.LogWarning("RabbitMQ connection unavailable for {Owner}; durable SQL work is retained.",settings.Owner);}
            finally{transport.ConsumerConnected(false);}
            await Task.Delay(TimeSpan.FromSeconds(pause),clock,stoppingToken);pause=Math.Min(10,pause*2);
        }
    }
}
public static class RabbitRegistration
{
    public static IServiceCollection AddRabbitCommerce<T>(this IServiceCollection services,string owner,string uri) where T:DbContext
    {
        var settings=new RabbitSettings(owner,uri);settings.Validate();services.AddSingleton(settings);
        services.AddSingleton<RabbitTransport>();services.AddSingleton<IMessageTransport>(s=>s.GetRequiredService<RabbitTransport>());
        services.AddSingleton<IMessageTransportHealth>(s=>s.GetRequiredService<RabbitTransport>());
        services.AddScoped<ReliableDispatcher<T>>();services.AddHostedService<RabbitWorker<T>>();return services;
    }
}
