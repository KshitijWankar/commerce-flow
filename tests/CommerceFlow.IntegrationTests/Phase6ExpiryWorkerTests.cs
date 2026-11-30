using System.Reflection;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Commerce;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommerceFlow.IntegrationTests;

public sealed class Phase6ExpiryWorkerTests
{
    public class ExpiryDouble : DispatchProxy
    {
        public Func<CancellationToken,Task<int>> Run {get;set;} = _=>throw new InvalidOperationException();
        protected override object? Invoke(MethodInfo? method,object?[]? args) =>
            method?.Name==nameof(ICommerce.ExpireAsync) ? Run((CancellationToken)args![1]!) : throw new NotSupportedException();
    }
    private sealed class ManualTime : TimeProvider
    {
        public TaskCompletionSource Created {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TickTimer? _timer;
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
        {Assert.Equal(TimeSpan.FromSeconds(30),period);_timer=new(callback,state);Created.SetResult();return _timer;}
        public void Tick()=>_timer!.Tick();
        private sealed class TickTimer(TimerCallback callback,object? state) : ITimer
        {
            private bool _disposed;
            public void Tick(){if(!_disposed) callback(state);}
            public bool Change(TimeSpan dueTime,TimeSpan period)=>!_disposed;
            public void Dispose()=>_disposed=true;
            public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}
        }
    }
    private sealed class Logs : ILogger<ReservationExpiryWorker>
    {
        public TaskCompletionSource Warning {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Success {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<T>(T state) where T:notnull=>null;
        public bool IsEnabled(LogLevel level)=>true;
        public void Log<T>(LogLevel level,EventId id,T state,Exception? error,Func<T,Exception?,string> formatter)
        {if(level==LogLevel.Warning)Warning.TrySetResult();if(level==LogLevel.Information)Success.TrySetResult();}
    }
    [Fact]
    public async Task Failed_batch_is_observed_and_next_timer_tick_recovers_without_busy_retry()
    {
        var calls=0;var commerce=DispatchProxy.Create<ICommerce,ExpiryDouble>();
        ((ExpiryDouble)(object)commerce).Run=_=>Interlocked.Increment(ref calls)==1
            ? Task.FromException<int>(new IOException("Fixture outage")) : Task.FromResult(1);
        using var services=new ServiceCollection().AddSingleton(commerce).BuildServiceProvider();
        var time=new ManualTime();var logs=new Logs();
        using var worker=new ReservationExpiryWorker(services.GetRequiredService<IServiceScopeFactory>(),time,logs);
        await worker.StartAsync(default);await time.Created.Task.WaitAsync(TimeSpan.FromSeconds(5));
        time.Tick();await logs.Warning.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(1,calls);
        time.Tick();await logs.Success.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(2,calls);
        await worker.StopAsync(default);Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }
    [Fact]
    public async Task Shutdown_cancels_active_expiry_and_finishes_without_another_tick()
    {
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commerce=DispatchProxy.Create<ICommerce,ExpiryDouble>();var calls=0;
        ((ExpiryDouble)(object)commerce).Run=async ct=>{Interlocked.Increment(ref calls);entered.SetResult();await Task.Delay(Timeout.Infinite,ct);return 0;};
        using var services=new ServiceCollection().AddSingleton(commerce).BuildServiceProvider();
        var time=new ManualTime();
        using var worker=new ReservationExpiryWorker(services.GetRequiredService<IServiceScopeFactory>(),time,new Logs());
        await worker.StartAsync(default);await time.Created.Task.WaitAsync(TimeSpan.FromSeconds(5));time.Tick();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));await worker.StopAsync(limit.Token);
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);Assert.Equal(1,calls);
    }
}
