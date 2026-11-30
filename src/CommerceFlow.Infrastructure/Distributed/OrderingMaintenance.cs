using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
namespace CommerceFlow.Infrastructure.Distributed;
public sealed class OrderingMaintenance(IDistributedCommerce commerce):ICommerceMaintenance
{public async Task RunAsync(CancellationToken ct){await commerce.ExpireAsync(ct);await commerce.ReconcileAsync(ct);}}
public sealed class DistributedProfileGuard(IDbContextFactory<CommerceFlowDbContext> factory):IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);DistributedSchema.Validate(db.Database.GetConnectionString()!);
        await using var tx=await db.Database.BeginTransactionAsync(ct);await MessageSchema.Lock(db,"commerce:profile-owner",ct);
        var marker=await db.Set<DistributedProfileMarker>().SingleOrDefaultAsync(ct);
        if(marker is null){db.Add(new DistributedProfileMarker());await db.SaveChangesAsync(ct);}
        else if(marker.Profile!="Distributed")throw new InvalidOperationException("Database processing authority conflicts with this host.");
        if(await db.InventoryItems.AnyAsync(ct)||await db.Payments.AnyAsync(ct))throw new InvalidOperationException("Distributed core contains legacy stock/payment authority. Use a fresh isolated dataset.");
        await tx.CommitAsync(ct);
    }
    public Task StopAsync(CancellationToken ct)=>Task.CompletedTask;
}
