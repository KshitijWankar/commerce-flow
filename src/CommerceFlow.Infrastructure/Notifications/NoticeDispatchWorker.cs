using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace CommerceFlow.Infrastructure.Notifications;

public sealed class NoticeDispatchWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<NoticeDispatchWorker> log):BackgroundService
{
    public static async Task<bool> DispatchOneAsync(IDbContextFactory<CommerceFlowDbContext> factory,
        NoticeDeliveryClient transport, TimeProvider clock, CancellationToken ct)
    {
        NotificationIntent? row;
        var lease = Guid.NewGuid(); var now = clock.GetUtcNow();
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            row = await db.Set<NotificationIntent>().FromSqlInterpolated($"""
                SELECT TOP(1) * FROM [messaging].[NotificationIntents] WITH(UPDLOCK,READPAST,READCOMMITTEDLOCK)
                WHERE [AcceptedAtUtc] IS NULL AND [Attempts]<6 AND [DueAtUtc]<={now}
                AND ([LeaseUntilUtc] IS NULL OR [LeaseUntilUtc]<={now}) ORDER BY [DueAtUtc],[Id]
                """).SingleOrDefaultAsync(ct);
            if (row is null) { await tx.CommitAsync(ct); return false; }
            row.LeaseId=lease; row.LeaseUntilUtc=now.AddSeconds(30); row.Attempts++;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        using var source=new System.Diagnostics.ActivitySource("CommerceFlow.Notifications");
        System.Diagnostics.ActivityContext.TryParse(row.TraceParent,null,out var parent);
        using var activity=source.StartActivity("notification.dispatch",System.Diagnostics.ActivityKind.Producer,parent);
        var accepted=false;
        try { await transport.AcceptAsync(row.Fact(), ct); accepted=true; }
        catch (OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch (Exception error) when(error is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException) { }
        await using var finish = await factory.CreateDbContextAsync(ct);
        var completedAt = accepted ? clock.GetUtcNow() : (DateTimeOffset?)null;
        await finish.Set<NotificationIntent>().Where(x=>x.Id==row.Id&&x.LeaseId==lease)
            .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.AcceptedAtUtc, completedAt)
                .SetProperty(x=>x.DueAtUtc, clock.GetUtcNow().AddSeconds(Math.Min(300,5*Math.Pow(2,row.Attempts))))
                .SetProperty(x=>x.LeaseId,(Guid?)null).SetProperty(x=>x.LeaseUntilUtc,(DateTimeOffset?)null),ct);
        return true;
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope=scopes.CreateScope();
                for(var count=0;count<10;count++)
                    if(!await DispatchOneAsync(scope.ServiceProvider.GetRequiredService<IDbContextFactory<CommerceFlowDbContext>>(),
                        scope.ServiceProvider.GetRequiredService<NoticeDeliveryClient>(),clock,stoppingToken))break;
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){log.LogWarning("Commerce notification dispatch is unavailable; durable intents retained.");}
            await Task.Delay(TimeSpan.FromSeconds(2),clock,stoppingToken);
        }
    }
}
