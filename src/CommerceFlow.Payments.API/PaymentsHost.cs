using CommerceFlow.ServiceDefaults;
using CommerceFlow.Transport.RabbitMQ;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Payments.Application;
using CommerceFlow.Payments.Infrastructure;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Payments.API;
public static class PaymentsHost
{
    public static WebApplication Build(string[] args,Action<IServiceCollection>? configure=null)
    {
        var b=WebApplication.CreateBuilder(new WebApplicationOptions{Args=args,ApplicationName=typeof(PaymentsHost).Assembly.GetName().Name});
        b.AddCommerceDefaults("CommerceFlow.payments");
        b.AddCommerceApiDocumentation("payments");
        if(!b.Environment.IsDevelopment())throw new InvalidOperationException("Only Development simulated payments are configured.");
        b.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=8192);
        var connection=PaymentsDatabase.Validate(b.Configuration.GetConnectionString("Payments")??throw new InvalidOperationException("Configure ConnectionStrings:Payments."));
        b.Services.AddDbContextFactory<PaymentsDbContext>(o=>o.UseSqlServer(connection));b.Services.AddSingleton(TimeProvider.System);
        b.Services.AddScoped<IPaymentStatus,PaymentQueries>();b.Services.AddScoped<ICommerceConsumer<PaymentsDbContext>,PaymentConsumer>();
        b.Services.AddScoped<ReliableConsumer<PaymentsDbContext>>();ServiceSecurity.Add(b.Services,b.Configuration,"payments");b.Services.AddProblemDetails();
        if(b.Configuration.GetValue<bool?>("Messaging:Enabled")??true)
        {
            b.Services.AddRabbitCommerce<PaymentsDbContext>("payments",b.Configuration["RabbitMQ:ConnectionUri"]??throw new InvalidOperationException("Configure RabbitMQ:ConnectionUri."));
        }
        else if(!b.Environment.IsDevelopment())throw new InvalidOperationException("Messaging may only be disabled in Development test hosts.");
        configure?.Invoke(b.Services);
        var app=b.Build();
        app.UseCommercePrivacy();
        if(b.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))app.UseForwardedHeaders();app.UseExceptionHandler(error=>error.Run(async c=>{
            await Results.Problem(statusCode:503,title:"Payment service unavailable.").ExecuteAsync(c);
        }));
        app.UseRouting();app.UseAuthentication();app.UseRateLimiter();app.UseAuthorization();app.MapGet("/health/live",()=>Results.Ok(new{status="live"}));
        app.MapGet("/health/ready",async(PaymentsDbContext db,IServiceProvider services,CancellationToken ct)=>(services.GetService<IMessageTransportHealth>()?.IsConnected??false)&&await db.Database.CanConnectAsync(ct)&&!(await db.Database.GetPendingMigrationsAsync(ct)).Any()?Results.Ok(new{status="ready"}):Results.StatusCode(503)).RequireAuthorization("read");
        app.MapGet("/internal/v1/payments/messages",async(PaymentsDbContext db,CancellationToken ct)=>Results.Ok(await db.Set<IncomingMessage>().Where(x=>x.State=="Quarantined").OrderBy(x=>x.CreatedAtUtc).Take(100).Select(x=>new QuarantinedMessageDto(x.Id,x.Consumer,x.State,x.Failures,x.ErrorCode,x.CreatedAtUtc,x.Body!="")).ToListAsync(ct))).RequireAuthorization("read");
        app.MapGet("/internal/v1/payments/{order:guid}",async(Guid order,IPaymentStatus payments,CancellationToken ct)=>
            await payments.FindAsync(order,ct) is {} status?Results.Ok(status):Results.NotFound()).RequireAuthorization("read");
        app.MapPost("/internal/v1/payments/messages/{id:guid}/replay",async(Guid id,ReplayRequest request,ReliableConsumer<PaymentsDbContext> consumer,CancellationToken ct)=>{
            await consumer.ReplayAsync(id,request.ActorId,request.Reason,ct);return Results.Accepted();
        }).RequireAuthorization("replay");
        app.MapOpenApi().RequireAuthorization("read");
        return app;
    }
}
