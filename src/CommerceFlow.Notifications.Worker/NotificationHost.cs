using CommerceFlow.ServiceDefaults;
using System.ComponentModel.DataAnnotations;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.Notifications.Worker;

public static class NotificationHost
{
    public static WebApplication Build(string[] args,Action<IServiceCollection>? configure=null)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {Args=args,ApplicationName=typeof(NotificationHost).Assembly.GetName().Name});
        builder.AddCommerceDefaults("CommerceFlow.notifications");
        builder.AddCommerceApiDocumentation("notifications");
        if(!builder.Environment.IsDevelopment())throw new InvalidOperationException("No production mail adapter is configured. Development provides private file simulation.");
        var key=Convert.FromBase64String(builder.Configuration["Notifications:SigningKey"]??throw new InvalidOperationException("Configure Notifications:SigningKey."));
        if(key.Length<32)throw new InvalidOperationException("Use at least 32 random bytes for the separate service signing key.");
        var connection=NotificationDatabase.Validate(builder.Configuration.GetConnectionString("Notifications")??throw new InvalidOperationException("Configure ConnectionStrings:Notifications."));
        builder.Services.AddDbContextFactory<NotificationDbContext>(o=>o.UseSqlServer(connection));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDataProtection().SetApplicationName("CommerceFlow.Notifications."+builder.Environment.EnvironmentName);
        builder.Services.AddSingleton<IDeliverySink>(new PrivateMailSink(builder.Configuration["Notifications:OutboxDirectory"]??PrivateMailSink.DefaultDirectory));
        builder.Services.AddScoped<IDeliveries,SqlDeliveries>();
        builder.Services.AddScoped<CommerceNoticeStore>();
        if(builder.Configuration.GetValue<bool>("Notifications:CommerceEnabled"))
        {
            CommerceNoticeWorker.ValidateConfiguration(builder.Configuration);
            builder.Services.AddHttpClient("notification-hints",client=>client.Timeout=TimeSpan.FromSeconds(2)).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler{AllowAutoRedirect=false});
            builder.Services.AddHostedService<CommerceNoticeWorker>();
        }
        builder.Services.AddControllers().AddApplicationPart(typeof(DeliveryController).Assembly);
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(o=>{
            o.RejectionStatusCode=429;
            o.AddPolicy("deliveries",context=>System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value??context.Connection.RemoteIpAddress?.ToString()??"unknown",
                _=>new System.Threading.RateLimiting.FixedWindowRateLimiterOptions {PermitLimit=100,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
        });
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o=>{
            o.MapInboundClaims=false;o.IncludeErrorDetails=false;
            o.TokenValidationParameters=new TokenValidationParameters {
                ValidateIssuer=true,ValidIssuer=DeliveryProtocol.Issuer,ValidateAudience=true,ValidAudience=DeliveryProtocol.Audience,
                ValidateIssuerSigningKey=true,IssuerSigningKey=new SymmetricSecurityKey(key),RequireSignedTokens=true,
                ValidateLifetime=true,RequireExpirationTime=true,ClockSkew=TimeSpan.FromSeconds(5),ValidAlgorithms=[SecurityAlgorithms.HmacSha256]
            };
        });
        builder.Services.AddAuthorization(o=>{
            o.AddPolicy("ManageCommerceNotice",p=>p.RequireAuthenticatedUser().RequireClaim("sub",DeliveryProtocol.Client).RequireClaim("scope",CommerceNoticeProtocol.ManageScope));
            o.AddPolicy("SubmitCommerceNotice",p=>p.RequireAuthenticatedUser().RequireClaim("sub",DeliveryProtocol.Client).RequireClaim("scope",CommerceNoticeProtocol.SubmitScope));
            o.AddPolicy("ReadCommerceNotice",p=>p.RequireAuthenticatedUser().RequireClaim("sub",DeliveryProtocol.Client).RequireClaim("scope",CommerceNoticeProtocol.ReadScope));
            o.AddPolicy("SubmitDelivery",p=>p.RequireAuthenticatedUser().RequireClaim("sub",DeliveryProtocol.Client).RequireClaim("scope",DeliveryProtocol.SubmitScope));
            o.AddPolicy("ReadDelivery",p=>p.RequireAuthenticatedUser().RequireClaim("sub",DeliveryProtocol.Client).RequireClaim("scope",DeliveryProtocol.ReadScope));
        });
        if(builder.Configuration.GetValue<bool?>("Notifications:EnableWorker")??true)builder.Services.AddHostedService<DeliveryWorker>();
        configure?.Invoke(builder.Services);
        var app=builder.Build();
        app.UseCommercePrivacy();
        if(builder.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))app.UseForwardedHeaders();
        app.UseExceptionHandler(handler=>handler.Run(async context=>{
            var error=context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()!.Error;
            var status=error switch {
                DeliveryHiddenException=>404,DeliveryConflictException or DbUpdateConcurrencyException=>409,
                ValidationException or ArgumentException=>400,
                SqlException {Number:1205 or 1222 or 51000}=>409,
                _=>503
            };
            context.Response.StatusCode=status;
            await Results.Problem(statusCode:status,title:status==404?"Not found.":status==409?"Delivery conflict.":status==400?"Invalid delivery.":"Delivery service unavailable.").ExecuteAsync(context);
        }));
        if(!app.Environment.IsDevelopment()){app.UseHsts();app.UseHttpsRedirection();}
        app.UseRouting();app.UseAuthentication();app.UseRateLimiter();app.UseAuthorization();
        app.MapControllers();
        app.MapGet("/health/live",()=>Results.Ok(new{status="live"}));
        app.MapGet("/health/ready",async (NotificationDbContext db,CancellationToken ct)=>
            await db.Database.CanConnectAsync(ct)&&!((await db.Database.GetPendingMigrationsAsync(ct)).Any())
                ?Results.Ok(new{status="ready"}):Results.StatusCode(503)).RequireAuthorization("ReadDelivery");
        app.MapOpenApi().RequireAuthorization("ReadDelivery");
        return app;
    }
}
