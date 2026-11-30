using System.Net.Http.Headers;
using System.Security.Claims;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.Notifications.Worker;

public sealed class CommerceNoticeWorker(IDbContextFactory<NotificationDbContext> factory,
    IConfiguration configuration,IHttpClientFactory clients,TimeProvider clock,ILogger<CommerceNoticeWorker> log):BackgroundService
{
    public static void ValidateConfiguration(IConfiguration configuration)
    {
        if(configuration["Notifications:HintBaseUrl"] is not {} endpoint)return;
        if(!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo)||uri.AbsolutePath!="/"||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Notification hints require a fixed HTTPS origin.");
        var key=Convert.FromBase64String(configuration["Notifications:HintSigningKey"]??throw new InvalidOperationException("Configure hint signing key."));
        if(key.Length<32)throw new InvalidOperationException("Hint signing key must contain 32 random bytes.");
        if(configuration["Notifications:SigningKey"] is {} deliveryKey&&System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(key,Convert.FromBase64String(deliveryKey)))
            throw new InvalidOperationException("Hint and delivery signing keys must differ.");
    }
    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        var now=clock.GetUtcNow();var lease=Guid.NewGuid();CommerceNoticeRow? row;
        await using(var db=await factory.CreateDbContextAsync(ct))
        {
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            row=await db.Set<CommerceNoticeRow>().FromSqlInterpolated($"""
                SELECT TOP(1) * FROM [notifications].[CommerceNotices] WITH(UPDLOCK,READPAST,READCOMMITTEDLOCK)
                WHERE [MailCompletedAtUtc] IS NULL AND [Attempts]<6 AND [DueAtUtc]<={now}
                AND ([LeaseUntilUtc] IS NULL OR [LeaseUntilUtc]<={now}) ORDER BY [DueAtUtc],[Id]
                """).SingleOrDefaultAsync(ct);
            if(row is null){await tx.CommitAsync(ct);return false;}
            row.LeaseId=lease;row.LeaseUntilUtc=now.AddSeconds(30);row.Attempts++;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        var directory=configuration["Notifications:CommerceOutboxDirectory"]??Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CommerceFlow","CommerceNotificationsOutbox");
        if(Path.GetFullPath(directory).Equals(Path.GetFullPath(PrivateMailSink.DefaultDirectory),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Keep commerce simulation separate from password-reset mail.");
        var fact=new CommerceNotice(row.Id,row.RecipientId,row.ResourceId,row.Kind,row.State,row.OccurredAtUtc,row.Audience);
        using var source=new System.Diagnostics.ActivitySource("CommerceFlow.Notifications");
        System.Diagnostics.ActivityContext.TryParse(row.TraceParent,null,out var parent);
        using var activity=source.StartActivity("notification.deliver",System.Diagnostics.ActivityKind.Consumer,parent);
        var completed=false;
        try {await new PrivateMailSink(directory).WriteCommerceAsync(fact,ct);completed=true;}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(IOException){log.LogWarning("Private commerce email simulation unavailable.");}
        if(completed)await HintAsync(fact,ct);
        await using var finish=await factory.CreateDbContextAsync(ct);
        await using var completion=await finish.Database.BeginTransactionAsync(ct);
        var completedAt=completed?clock.GetUtcNow():(DateTimeOffset?)null;
        var changed=await finish.Set<CommerceNoticeRow>().Where(x=>x.Id==row.Id&&x.LeaseId==lease)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.MailCompletedAtUtc,completedAt)
                .SetProperty(x=>x.DueAtUtc,clock.GetUtcNow().AddSeconds(Math.Min(300,5*Math.Pow(2,row.Attempts))))
                .SetProperty(x=>x.LeaseId,(Guid?)null).SetProperty(x=>x.LeaseUntilUtc,(DateTimeOffset?)null),ct);
        if(changed==1){finish.Add(new CommerceNoticeAudit{Id=Guid.NewGuid(),NoticeId=row.Id,Action=completed?"MailSimulated":"MailRetry",AtUtc=clock.GetUtcNow()});await finish.SaveChangesAsync(ct);}
        await completion.CommitAsync(ct);
        return true;
    }
    private async Task HintAsync(CommerceNotice fact,CancellationToken ct)
    {
        var destination=configuration["Notifications:HintBaseUrl"];
        if(string.IsNullOrWhiteSpace(destination))return; // Durable inbox always recovers missed hints.
        var uri=new Uri(new Uri(destination),"internal/v1/notification-hints");
        if(uri.Scheme!="https")throw new InvalidOperationException("Notification hints require HTTPS.");
        var key=Convert.FromBase64String(configuration["Notifications:HintSigningKey"]??throw new InvalidOperationException("Configure hint signing key."));
        if(key.Length<32)throw new InvalidOperationException("Hint signing key must have 32 random bytes.");
        if(configuration["Notifications:SigningKey"] is {} deliveryKey&&System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(key,Convert.FromBase64String(deliveryKey)))
            throw new InvalidOperationException("Hint and delivery signing keys must differ.");
        var now=clock.GetUtcNow().UtcDateTime;
        var token=new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
            Issuer="CommerceFlow.NotificationHints",Audience=CommerceNoticeProtocol.HintAudience,IssuedAt=now,NotBefore=now,Expires=now.AddMinutes(1),
            Subject=new ClaimsIdentity([new("sub","notifications-worker"),new("scope",CommerceNoticeProtocol.HintScope)]),
            SigningCredentials=new(new SymmetricSecurityKey(key),SecurityAlgorithms.HmacSha256)});
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,uri){Content=JsonContent.Create(new NotificationHint(fact.RecipientId,fact.Audience))};
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            using var client=clients.CreateClient("notification-hints");
            using var response=await client.SendAsync(request,ct);
            // No durable status depends on a volatile hint reaching a browser.
            if(!response.IsSuccessStatusCode)log.LogDebug("Notification refresh hint unavailable; inbox retained.");
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception error) when(error is HttpRequestException or OperationCanceledException)
        {log.LogDebug("Notification refresh hint unavailable; inbox retained.");}
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2),clock);
        try
        {
            while(await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    for(var count=0;count<10;count++)if(!await DispatchOneAsync(ct))break;
                    var directory=configuration["Notifications:CommerceOutboxDirectory"]??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CommerceFlow","CommerceNotificationsOutbox");
                    await new PrivateMailSink(directory).PurgeCommerceAsync(clock.GetUtcNow(),ct);
                }
                catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
                catch(Exception){log.LogWarning("Commerce notice worker unavailable; durable records retained.");}
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }
}
