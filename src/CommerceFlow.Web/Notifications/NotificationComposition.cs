using CommerceFlow.Contracts.Notifications.V1;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.Web.Notifications;

public static class NotificationComposition
{
    public static void AddNotifications(this WebApplicationBuilder builder)
    {
        if(!builder.Configuration.GetValue<bool>("Notifications:CommerceEnabled"))return;
        var key=Convert.FromBase64String(builder.Configuration["Notifications:HintSigningKey"]??throw new InvalidOperationException("Configure notification hint key."));
        if(key.Length<32)throw new InvalidOperationException("Notification hint key must contain 32 random bytes.");
        builder.Services.AddAuthentication().AddJwtBearer("NotificationHints",o=>{
            o.MapInboundClaims=false;o.IncludeErrorDetails=false;
            o.TokenValidationParameters=new TokenValidationParameters {ValidateIssuer=true,ValidIssuer="CommerceFlow.NotificationHints",
                ValidateAudience=true,ValidAudience=CommerceNoticeProtocol.HintAudience,ValidateIssuerSigningKey=true,
                IssuerSigningKey=new SymmetricSecurityKey(key),RequireSignedTokens=true,ValidateLifetime=true,RequireExpirationTime=true,
                ValidAlgorithms=[SecurityAlgorithms.HmacSha256],ClockSkew=TimeSpan.FromSeconds(5)};
        });
        builder.Services.AddAuthorization(o=>o.AddPolicy("ReceiveNotificationHint",p=>p.AddAuthenticationSchemes("NotificationHints")
            .RequireAuthenticatedUser().RequireClaim("sub","notifications-worker").RequireClaim("scope",CommerceNoticeProtocol.HintScope)));
        builder.Services.AddRateLimiter(o=>o.AddPolicy("notification-hubs",ctx=>System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString()??"unknown",_=>new System.Threading.RateLimiting.FixedWindowRateLimiterOptions{PermitLimit=120,Window=TimeSpan.FromMinutes(1),QueueLimit=0})));
        builder.Services.AddSignalR(o=>{o.MaximumReceiveMessageSize=1024;o.EnableDetailedErrors=false;o.MaximumParallelInvocationsPerClient=1;});
        builder.Services.AddSingleton<NotificationConnections>();builder.Services.AddHostedService<NotificationConnectionMonitor>();
    }
    public static void MapNotifications(this WebApplication app)
    {
        if(!app.Configuration.GetValue<bool>("Notifications:CommerceEnabled"))return;
        app.MapHub<NotificationHub>("/hubs/notifications",o=>{o.CloseOnAuthenticationExpiration=true;}).RequireRateLimiting("notification-hubs");
        app.MapPost("/internal/v1/notification-hints",async(NotificationHint hint,IHubContext<NotificationHub> hub)=>{
            if(hint.Audience=="customer"&&hint.RecipientId!=Guid.Empty)
                await hub.Clients.Group("customer:"+hint.RecipientId.ToString("N")).SendAsync("refresh");
            else if(hint.Audience=="administrator"&&hint.RecipientId==Guid.Empty)
                await hub.Clients.Group("administrators").SendAsync("refresh");
            else return Results.BadRequest();
            return Results.NoContent();
        }).RequireAuthorization("ReceiveNotificationHint");
    }
}
