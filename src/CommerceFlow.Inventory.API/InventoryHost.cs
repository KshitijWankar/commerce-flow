using CommerceFlow.ServiceDefaults;
using CommerceFlow.Transport.RabbitMQ;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Inventory.Application;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Inventory.API;
public static class InventoryHost
{
    public static WebApplication Build(string[] args,Action<IServiceCollection>? configure=null)
    {
        var b=WebApplication.CreateBuilder(new WebApplicationOptions{Args=args,ApplicationName=typeof(InventoryHost).Assembly.GetName().Name});
        b.AddCommerceDefaults("CommerceFlow.inventory");
        b.AddCommerceApiDocumentation("inventory");
        b.Services.AddSingleton(new InventoryNoticeOptions { Enabled=b.Configuration.GetValue<bool>("Notifications:CommerceEnabled") });
        b.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=8192);
        var connection=InventoryDatabase.Validate(b.Configuration.GetConnectionString("Inventory")??throw new InvalidOperationException("Configure ConnectionStrings:Inventory."));
        b.Services.AddDbContextFactory<InventoryDbContext>(o=>o.UseSqlServer(connection));b.Services.AddSingleton(TimeProvider.System);
        b.Services.AddScoped<IInventoryManagement,InventoryManagement>();b.Services.AddScoped<ICommerceConsumer<InventoryDbContext>,InventoryConsumer>();
        b.Services.AddScoped<ReliableConsumer<InventoryDbContext>>();ServiceSecurity.Add(b.Services,b.Configuration,"inventory");b.Services.AddProblemDetails();
        if(b.Configuration.GetValue<bool?>("Messaging:Enabled")??true)
        {
            b.Services.AddRabbitCommerce<InventoryDbContext>("inventory",b.Configuration["RabbitMQ:ConnectionUri"]??throw new InvalidOperationException("Configure RabbitMQ:ConnectionUri."));
            b.Services.AddScoped<ICommerceMaintenance,InventoryMaintenance>();b.Services.AddHostedService<CommerceMaintenanceWorker>();
        }
        else if(!b.Environment.IsDevelopment())throw new InvalidOperationException("Messaging may only be disabled in Development test hosts.");
        configure?.Invoke(b.Services);
        var app=b.Build();
        app.UseCommercePrivacy();
        if(b.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))app.UseForwardedHeaders();app.UseExceptionHandler(error=>error.Run(async c=>{
            var e=c.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()!.Error;
            var status=e is ArgumentException?400:e is InvalidOperationException or DbUpdateConcurrencyException?409:503;
            await Results.Problem(statusCode:status,title:status==400?"Invalid inventory request.":status==409?"Inventory changed; reload.":"Inventory unavailable.").ExecuteAsync(c);
        }));
        if(!app.Environment.IsDevelopment()){app.UseHsts();app.UseHttpsRedirection();}
        app.UseRouting();app.UseAuthentication();app.UseRateLimiter();app.UseAuthorization();app.MapGet("/health/live",()=>Results.Ok(new{status="live"}));
        app.MapGet("/health/ready",async(InventoryDbContext db,IServiceProvider services,CancellationToken ct)=>(services.GetService<IMessageTransportHealth>()?.IsConnected??false)&&await db.Database.CanConnectAsync(ct)&&!(await db.Database.GetPendingMigrationsAsync(ct)).Any()?Results.Ok(new{status="ready"}):Results.StatusCode(503)).RequireAuthorization("read");
        app.MapGet("/internal/v1/inventory",async(IInventoryManagement inventory,CancellationToken ct)=>Results.Ok(await inventory.ListAsync(ct))).RequireAuthorization("read");
        app.MapGet("/internal/v1/inventory/{variant:guid}/movements",async(Guid variant,IInventoryManagement inventory,CancellationToken ct)=>Results.Ok(await inventory.MovementsAsync(variant,ct))).RequireAuthorization("read");
        app.MapGet("/internal/v1/inventory/reservations/{order:guid}",async(Guid order,InventoryDbContext db,CancellationToken ct)=>
            await db.Fences.Where(x=>x.OrderId==order).Select(x=>new ReservationStatusDto(x.OrderId,x.CustomerId,x.State,x.Agreement)).SingleOrDefaultAsync(ct) is {} state?Results.Ok(state):Results.NotFound()).RequireAuthorization("read");
        app.MapGet("/internal/v1/inventory/messages",async(InventoryDbContext db,CancellationToken ct)=>Results.Ok(await db.Set<IncomingMessage>().Where(x=>x.State=="Quarantined").OrderBy(x=>x.CreatedAtUtc).Take(100).Select(x=>new QuarantinedMessageDto(x.Id,x.Consumer,x.State,x.Failures,x.ErrorCode,x.CreatedAtUtc,x.Body!="")).ToListAsync(ct))).RequireAuthorization("read");
        app.MapGet("/internal/v1/inventory/{variant:guid}",async(Guid variant,IInventoryManagement inventory,CancellationToken ct)=>
            await inventory.FindAsync(variant,ct) is {} stock?Results.Ok(stock):Results.NotFound()).RequireAuthorization("read");
        app.MapPost("/internal/v1/inventory/{variant:guid}/adjustments",async(Guid variant,StockAdjustmentRequest request,IInventoryManagement inventory,CancellationToken ct)=>
            Results.Ok(await inventory.AdjustAsync(variant,request,ct))).RequireAuthorization("write");
        app.MapPost("/internal/v1/inventory/messages/{id:guid}/replay",async(Guid id,ReplayRequest request,ReliableConsumer<InventoryDbContext> consumer,CancellationToken ct)=>{
            await consumer.ReplayAsync(id,request.ActorId,request.Reason,ct);return Results.Accepted();
        }).RequireAuthorization("replay");
        app.MapOpenApi().RequireAuthorization("read");
        return app;
    }
}
